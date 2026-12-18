using System.Text;
using Rex.Media.Net;

namespace Rex.Media.Tests.Net;

public sealed class HttpWireTests
{
    [Fact]
    public void MapsReasonPhrasesFormatsSseAndChecksSameOrigin()
    {
        foreach (var code in new[] { 200, 202, 204, 206, 400, 401, 403, 404, 405, 413, 416, 429, 500 })
        {
            Assert.False(string.IsNullOrWhiteSpace(HttpWire.ReasonPhrase(code)));
        }

        var sse = HttpWire.FormatSseEvent("state\r\n", "{\"a\":1,\n\"b\":2}");
        Assert.Equal("event: state\ndata: {\"a\":1, \"b\":2}\n\n", sse);

        Assert.True(HttpWire.IsSameOriginPost("GET", null, "https://evil.test", "192.168.1.5:45870"));
        Assert.False(HttpWire.IsSameOriginPost("POST", "text/plain", null, "192.168.1.5:45870"));
        Assert.True(HttpWire.IsSameOriginPost("POST", "application/json; charset=utf-8", null, null));
        Assert.False(HttpWire.IsSameOriginPost("POST", "application/json", "http://192.168.1.5:45870", null));
        Assert.True(HttpWire.IsSameOriginPost("POST", "application/json", "http://192.168.1.5:45870", "192.168.1.5:45870"));
        Assert.True(HttpWire.IsSameOriginPost("POST", "application/json", "192.168.1.5:45870", "192.168.1.5:45870"));
        Assert.False(HttpWire.IsSameOriginPost("POST", "application/json", "http://evil.test", "192.168.1.5:45870"));
        Assert.True(HttpWire.IsSameOriginPost("POST", "application/octet-stream", null, null, requireJson: false));
    }

    [Fact]
    public void ParsesRangesQueriesAndExtensions()
    {
        Assert.False(HttpWire.TryParseRange(null, 100, out _, out _, out var inv));
        Assert.False(inv);

        Assert.False(HttpWire.TryParseRange("items=0-5", 100, out _, out _, out inv));
        Assert.True(inv);

        Assert.False(HttpWire.TryParseRange("bytes=0", 100, out _, out _, out inv));
        Assert.True(inv);

        Assert.False(HttpWire.TryParseRange("bytes=-0", 100, out _, out _, out inv));
        Assert.True(inv);

        Assert.True(HttpWire.TryParseRange("bytes=-25", 100, out var start, out var end, out inv));
        Assert.Equal((75, 99), (start, end));

        Assert.False(HttpWire.TryParseRange("bytes=200-300", 100, out _, out _, out inv));
        Assert.True(inv);

        Assert.True(HttpWire.TryParseRange("bytes=10-", 100, out start, out end, out inv));
        Assert.Equal((10, 99), (start, end));

        Assert.False(HttpWire.TryParseRange("bytes=20-10", 100, out _, out _, out inv));
        Assert.True(inv);

        Assert.True(HttpWire.TryParseRange("bytes=10-500", 100, out start, out end, out inv));
        Assert.Equal((10, 99), (start, end));

        var query = HttpWire.ParseQueryString("/api/v1/library?view=Videos&flag&q=sci+fi%20hit", out var path);
        Assert.Equal("/api/v1/library", path);
        Assert.Equal("Videos", query["view"]);
        Assert.Equal(string.Empty, query["flag"]);
        Assert.Equal("sci fi hit", query["q"]);
        Assert.Empty(HttpWire.ParseQueryString("/plain", out var plainPath));
        Assert.Equal("/plain", plainPath);

        foreach (var ext in new[] { ".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".ts", ".m2ts", ".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".aac", ".png", ".jpg", ".gif", ".webp", ".vtt", ".svg", ".xyz" })
        {
            Assert.NotEmpty(HttpWire.ContentTypeForExtension(ext));
        }
    }

    [Fact]
    public async Task ReadsHttpHeadAndValidatesMalformedOrOversizedHeaders()
    {
        var raw = Encoding.ASCII.GetBytes("post /api/v1/pair?x=1 HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 4\r\n\r\nBODY");
        await using var ms = new MemoryStream(raw);
        var head = await HttpWire.ReadHeadAsync(ms, 4096, TestContext.Current.CancellationToken);
        Assert.NotNull(head);
        Assert.Equal("POST", head.Value.Method);
        Assert.Equal("/api/v1/pair?x=1", head.Value.RawTarget);
        Assert.Equal("127.0.0.1", head.Value.Headers["host"]);
        Assert.Equal("BODY", Encoding.ASCII.GetString(head.Value.Leftover));

        var trickled = await HttpWire.ReadHeadAsync(new TrickleStream(raw, 4), 4096, TestContext.Current.CancellationToken);
        Assert.NotNull(trickled);
        Assert.Equal("POST", trickled.Value.Method);

        await using var empty = new MemoryStream();
        Assert.Null(await HttpWire.ReadHeadAsync(empty, 4096, TestContext.Current.CancellationToken));

        await using var badLine = new MemoryStream(Encoding.ASCII.GetBytes("BADLINE\r\n\r\n"));
        await Assert.ThrowsAsync<InvalidDataException>(() => HttpWire.ReadHeadAsync(badLine, 4096, TestContext.Current.CancellationToken));

        await using var tooLarge = new MemoryStream(new byte[256]);
        await Assert.ThrowsAsync<InvalidDataException>(() => HttpWire.ReadHeadAsync(tooLarge, 64, TestContext.Current.CancellationToken));
    }

    private sealed class TrickleStream(byte[] data, int chunkSize) : Stream
    {
        private int _offset;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = Math.Min(chunkSize, Math.Min(count, data.Length - _offset));
            Array.Copy(data, _offset, buffer, offset, n);
            _offset += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
