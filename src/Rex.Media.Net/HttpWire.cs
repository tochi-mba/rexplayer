// Spec: RFC 9110 (HTTP Semantics) §14.1.2 (Byte Ranges), RFC 9112 (HTTP/1.1), WHATWG HTML Living Standard §9.2 (Server-Sent Events).

using System.Globalization;
using System.Net;
using System.Text;

namespace Rex.Media.Net;

/// <summary>Parsed inbound HTTP/1.1 request passed to the remote router.</summary>
public sealed class HttpRequestData
{
    public required string Method { get; init; }
    public required string RawTarget { get; init; }
    public required string Path { get; init; }
    public required IReadOnlyDictionary<string, string> Query { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public byte[] Body { get; init; } = [];
    public Func<Stream, CancellationToken, Task>? CopyBodyToAsync { get; init; }
    public long ContentLength { get; init; }
    public required IPAddress RemoteAddress { get; init; }
}

/// <summary>Writer passed to SSE stream handlers.</summary>
public sealed class SseWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    internal SseWriter(Stream stream)
    {
        _stream = stream;
    }

    public async Task WriteEventAsync(string eventName, string jsonData, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(HttpWire.FormatSseEvent(eventName, jsonData));
        var chunkHeader = Encoding.ASCII.GetBytes($"{bytes.Length:x}\r\n");
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(chunkHeader, cancellationToken).ConfigureAwait(false);
            await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _stream.WriteAsync("\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Dispose() => _writeLock.Dispose();
}

/// <summary>Outbound HTTP/1.1 response returned by the router and streamed by <see cref="LocalHttpServer"/>.</summary>
public sealed class HttpResponseData
{
    public int StatusCode { get; init; } = 200;
    public string ContentType { get; init; } = "application/json; charset=utf-8";
    public byte[]? BodyBytes { get; init; }
    public string? FilePath { get; init; }
    public string? RangeHeader { get; init; }
    public string? SetCookie { get; init; }
    public string? CacheControl { get; init; }
    public Func<SseWriter, CancellationToken, Task>? SseHandler { get; init; }

    public static HttpResponseData Json(int status, string json, string? setCookie = null) => new()
    {
        StatusCode = status,
        ContentType = "application/json; charset=utf-8",
        BodyBytes = Encoding.UTF8.GetBytes(json),
        SetCookie = setCookie,
        CacheControl = "no-store",
    };

    public static HttpResponseData Text(int status, string contentType, string text, string? setCookie = null, string? cacheControl = null) => new()
    {
        StatusCode = status,
        ContentType = contentType,
        BodyBytes = Encoding.UTF8.GetBytes(text),
        SetCookie = setCookie,
        CacheControl = cacheControl,
    };

    public static HttpResponseData Bytes(int status, string contentType, byte[] bytes, string? setCookie = null, string? cacheControl = null) => new()
    {
        StatusCode = status,
        ContentType = contentType,
        BodyBytes = bytes,
        SetCookie = setCookie,
        CacheControl = cacheControl,
    };

    public static HttpResponseData File(string path, string contentType, string? rangeHeader) => new()
    {
        StatusCode = 200,
        ContentType = contentType,
        FilePath = path,
        RangeHeader = rangeHeader,
        CacheControl = "no-cache",
    };

    public static HttpResponseData Sse(Func<SseWriter, CancellationToken, Task> handler) => new()
    {
        StatusCode = 200,
        ContentType = "text/event-stream; charset=utf-8",
        CacheControl = "no-store",
        SseHandler = handler,
    };
}

/// <summary>Pure HTTP/1.1 wire parsing, byte-range evaluation, CSRF checks, and SSE formatting.</summary>
public static class HttpWire
{
    public const int MaxHeaderBytes = 32 * 1024;

    public static string ReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        202 => "Accepted",
        204 => "No Content",
        206 => "Partial Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        413 => "Payload Too Large",
        416 => "Range Not Satisfiable",
        429 => "Too Many Requests",
        _ => "Internal Server Error",
    };

    public static string FormatSseEvent(string eventName, string jsonData)
    {
        var cleanEvent = eventName.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
        var cleanData = jsonData.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        return $"event: {cleanEvent}\ndata: {cleanData}\n\n";
    }

    public static bool IsSameOriginPost(string method, string? contentType, string? origin, string? host, bool requireJson = true)
    {
        if (!method.Equals("POST", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (requireJson)
        {
            var mediaType = contentType?.Split(';', 2)[0].Trim();
            if (mediaType is null || !mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(origin))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var originHost = origin.Contains("://", StringComparison.Ordinal)
            ? origin[(origin.IndexOf("://", StringComparison.Ordinal) + 3)..]
            : origin;
        return originHost.Trim().TrimEnd('/').Equals(host.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseRange(string? rangeHeader, long totalLength, out long start, out long end, out bool invalid)
    {
        start = 0;
        end = Math.Max(0, totalLength - 1);
        invalid = false;
        if (string.IsNullOrWhiteSpace(rangeHeader))
        {
            return false;
        }

        var trimmed = rangeHeader.Trim();
        if (!trimmed.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || totalLength <= 0)
        {
            invalid = true;
            return false;
        }

        var spec = trimmed[6..].Split(',', 2)[0].Trim();
        var dash = spec.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            invalid = true;
            return false;
        }

        var left = spec[..dash].Trim();
        var right = spec[(dash + 1)..].Trim();
        if (left.Length == 0)
        {
            if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix) || suffix <= 0)
            {
                invalid = true;
                return false;
            }

            start = Math.Max(0, totalLength - suffix);
            end = totalLength - 1;
            return true;
        }

        if (!long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out start) || start >= totalLength)
        {
            invalid = true;
            return false;
        }

        if (right.Length == 0)
        {
            end = totalLength - 1;
            return true;
        }

        if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < start)
        {
            invalid = true;
            return false;
        }

        end = Math.Min(end, totalLength - 1);
        return true;
    }

    public static Dictionary<string, string> ParseQueryString(string rawTarget, out string path)
    {
        var qIdx = rawTarget.IndexOf('?', StringComparison.Ordinal);
        path = qIdx < 0 ? rawTarget : rawTarget[..qIdx];
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (qIdx < 0 || qIdx + 1 >= rawTarget.Length)
        {
            return query;
        }

        foreach (var pair in rawTarget[(qIdx + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq < 0)
            {
                query[Uri.UnescapeDataString(pair.Replace('+', ' '))] = string.Empty;
            }
            else
            {
                var k = Uri.UnescapeDataString(pair[..eq].Replace('+', ' '));
                var v = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
                query[k] = v;
            }
        }

        return query;
    }

    public static async Task<(string Method, string RawTarget, Dictionary<string, string> Headers, byte[] Leftover)?> ReadHeadAsync(
        Stream stream,
        int maxHeaderBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var collected = new MemoryStream();
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            if (collected.Length + read > maxHeaderBytes)
            {
                throw new InvalidDataException("HTTP request headers exceed limit.");
            }

            collected.Write(buffer, 0, read);
            headerEnd = FindHeaderEnd(collected.GetBuffer(), (int)collected.Length);
        }

        var all = collected.GetBuffer();
        var totalLen = (int)collected.Length;
        var headText = Encoding.ASCII.GetString(all, 0, headerEnd);
        var leftoverLen = totalLen - (headerEnd + 4);
        var leftover = new byte[leftoverLen];
        if (leftoverLen > 0)
        {
            Buffer.BlockCopy(all, headerEnd + 4, leftover, 0, leftoverLen);
        }

        var lines = headText.Split("\r\n");
        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2)
        {
            throw new InvalidDataException("Malformed HTTP request line.");
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                var key = lines[i][..colon].Trim();
                var value = lines[i][(colon + 1)..].Trim();
                headers[key] = value;
            }
        }

        return (parts[0].ToUpperInvariant(), parts[1], headers, leftover);
    }

    public static string ContentTypeForExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".avi" => "video/x-msvideo",
        ".ts" or ".m2ts" => "video/mp2t",
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".wav" => "audio/wav",
        ".ogg" or ".oga" => "audio/ogg",
        ".opus" => "audio/opus",
        ".m4a" or ".aac" => "audio/mp4",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".vtt" => "text/vtt; charset=utf-8",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream",
    };

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (var i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }
}
