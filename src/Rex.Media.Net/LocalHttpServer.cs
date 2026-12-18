// Spec: RFC 9112 (HTTP/1.1 Message Syntax and Routing).

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Rex.Media.Net;

/// <summary>Embedded zero-dependency TCP HTTP/1.1 server supporting JSON APIs, Range media streaming, streaming uploads, and SSE.</summary>
public sealed class LocalHttpServer : IDisposable
{
    public const int DefaultSmallBodyLimit = 256 * 1024;
    public const long DefaultUploadLimit = 2L * 1024 * 1024 * 1024;
    private const int MaxConnections = 64;

    private readonly TcpListener _listener;
    private readonly Func<HttpRequestData, CancellationToken, Task<HttpResponseData>> _handler;
    private readonly Func<string, bool> _isStreamingUpload;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _slots;
    private readonly Task _acceptLoop;

    public LocalHttpServer(
        IPAddress bindAddress,
        int port,
        Func<HttpRequestData, CancellationToken, Task<HttpResponseData>> handler,
        Func<string, bool>? isStreamingUpload = null,
        int maxConnections = MaxConnections)
    {
        ArgumentNullException.ThrowIfNull(bindAddress);
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _isStreamingUpload = isStreamingUpload ?? (_ => false);
        _slots = new SemaphoreSlim(maxConnections, maxConnections);
        _listener = new TcpListener(bindAddress, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
                break;
            }

            if (!_slots.Wait(0))
            {
                client.Dispose();
                continue;
            }

            _ = Task.Run(() => ServeClientAsync(client));
        }
    }

    private async Task ServeClientAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                headerCts.CancelAfter(TimeSpan.FromSeconds(10));
                var remoteAddress = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;

                (string Method, string RawTarget, Dictionary<string, string> Headers, byte[] Leftover)? head;
                try
                {
                    head = await HttpWire.ReadHeadAsync(stream, HttpWire.MaxHeaderBytes, headerCts.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException ex)
                {
                    await WriteResponseAsync(stream, HttpResponseData.Json(400, $"{{\"error\":\"{EscapeJson(ex.Message)}\"}}"), "GET", _cts.Token).ConfigureAwait(false);
                    return;
                }

                if (head is null)
                {
                    return;
                }

                var (method, rawTarget, headers, leftover) = head.Value;
                var query = HttpWire.ParseQueryString(rawTarget, out var path);
                long contentLength = 0;
                if (headers.TryGetValue("Content-Length", out var lenText)
                    && (!long.TryParse(lenText, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength) || contentLength < 0))
                {
                    await WriteResponseAsync(stream, HttpResponseData.Json(400, "{\"error\":\"Invalid Content-Length.\"}"), method, _cts.Token).ConfigureAwait(false);
                    return;
                }

                var streamingUpload = _isStreamingUpload(path);
                var bodyLimit = streamingUpload ? DefaultUploadLimit : DefaultSmallBodyLimit;
                if (contentLength > bodyLimit)
                {
                    await WriteResponseAsync(stream, HttpResponseData.Json(413, "{\"error\":\"Payload too large.\"}"), method, _cts.Token).ConfigureAwait(false);
                    return;
                }

                byte[] bodyBytes = [];
                Func<Stream, CancellationToken, Task>? copyBodyToAsync = null;
                if (contentLength > 0)
                {
                    if (streamingUpload)
                    {
                        copyBodyToAsync = (dest, ct) => CopyFixedBytesAsync(stream, leftover, contentLength, dest, ct);
                    }
                    else
                    {
                        using var ms = new MemoryStream((int)contentLength);
                        await CopyFixedBytesAsync(stream, leftover, contentLength, ms, headerCts.Token).ConfigureAwait(false);
                        bodyBytes = ms.ToArray();
                    }
                }

                var request = new HttpRequestData
                {
                    Method = method,
                    RawTarget = rawTarget,
                    Path = path,
                    Query = query,
                    Headers = headers,
                    Body = bodyBytes,
                    CopyBodyToAsync = copyBodyToAsync,
                    ContentLength = contentLength,
                    RemoteAddress = remoteAddress,
                };

                var response = await _handler(request, _cts.Token).ConfigureAwait(false);
                await WriteResponseAsync(stream, response, method, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            // Client closed or server stopping.
        }
        finally
        {
            _slots.Release();
        }
    }

    private static async Task WriteResponseAsync(Stream stream, HttpResponseData response, string method, CancellationToken cancellationToken)
    {
        if (response.SseHandler is { } sseHandler)
        {
            var head = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\n" +
                $"Content-Type: {response.ContentType}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n" +
                "Transfer-Encoding: chunked\r\n\r\n");
            await stream.WriteAsync(head, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            using var sseWriter = new SseWriter(stream);
            await sseHandler(sseWriter, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (response.FilePath is { } filePath)
        {
            await WriteFileResponseAsync(stream, filePath, response.ContentType, response.RangeHeader, method, cancellationToken).ConfigureAwait(false);
            return;
        }

        var body = response.BodyBytes ?? [];
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.StatusCode} {HttpWire.ReasonPhrase(response.StatusCode)}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {response.ContentType}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n");
        if (response.CacheControl is { } cacheControl)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Cache-Control: {cacheControl}\r\n");
        }

        if (response.SetCookie is { } cookie)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Set-Cookie: {cookie}\r\n");
        }

        sb.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), cancellationToken).ConfigureAwait(false);
        if (!method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) && body.Length > 0)
        {
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteFileResponseAsync(
        Stream stream,
        string path,
        string contentType,
        string? rangeHeader,
        string method,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            await WriteResponseAsync(stream, HttpResponseData.Json(404, "{\"error\":\"Media file not found.\"}"), method, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, useAsync: true);
        var total = file.Length;
        var hasRange = HttpWire.TryParseRange(rangeHeader, total, out var start, out var end, out var invalidRange);
        if (invalidRange)
        {
            var errHeaders = Encoding.ASCII.GetBytes(
                "HTTP/1.1 416 Range Not Satisfiable\r\n" +
                $"Content-Range: bytes */{total}\r\n" +
                "Content-Length: 0\r\n" +
                "Connection: close\r\n\r\n");
            await stream.WriteAsync(errHeaders, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var count = total == 0 ? 0 : (end - start + 1);
        var status = hasRange ? 206 : 200;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} {HttpWire.ReasonPhrase(status)}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {contentType}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {count}\r\n");
        if (hasRange)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Content-Range: bytes {start}-{end}/{total}\r\n");
        }

        sb.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), cancellationToken).ConfigureAwait(false);

        if (!method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) && count > 0)
        {
            file.Position = start;
            var buffer = new byte[64 * 1024];
            var remaining = count;
            while (remaining > 0)
            {
                var toRead = (int)Math.Min(buffer.Length, remaining);
                var n = await file.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                await stream.WriteAsync(buffer.AsMemory(0, n), cancellationToken).ConfigureAwait(false);
                remaining -= n;
            }
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string EscapeJson(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        _acceptLoop.GetAwaiter().GetResult();
        _slots.Dispose();
        _cts.Dispose();
    }

    private static async Task CopyFixedBytesAsync(Stream source, byte[] leftover, long contentLength, Stream destination, CancellationToken cancellationToken)
    {
        var remaining = contentLength;
        if (leftover.Length > 0 && remaining > 0)
        {
            var initial = (int)Math.Min(leftover.Length, remaining);
            await destination.WriteAsync(leftover.AsMemory(0, initial), cancellationToken).ConfigureAwait(false);
            remaining -= initial;
        }

        var buffer = new byte[64 * 1024];
        while (remaining > 0)
        {
            var want = (int)Math.Min(buffer.Length, remaining);
            var read = await source.ReadAsync(buffer.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of HTTP request body.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
        }
    }
}
