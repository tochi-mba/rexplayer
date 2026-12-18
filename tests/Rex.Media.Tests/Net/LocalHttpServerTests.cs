using System.Net;
using System.Net.Sockets;
using System.Text;
using Rex.Media.Net;

namespace Rex.Media.Tests.Net;

public sealed class LocalHttpServerTests
{
    [Fact]
    public async Task HandlesRequestsFilesRangesUploadsSseAndMalformedInputs()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), "rex-http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mediaFile = Path.Combine(tempDir, "sample.mp4");
            await File.WriteAllBytesAsync(mediaFile, "0123456789ABCDEF"u8.ToArray(), ct);

            byte[] uploadedBytes = [];
            using var server = new LocalHttpServer(
                IPAddress.Loopback,
                0,
                async (req, token) =>
                {
                    if (req.Path == "/json")
                    {
                        return HttpResponseData.Json(202, "{\"ok\":true}", setCookie: "rex_session=abc");
                    }

                    if (req.Path == "/text")
                    {
                        return HttpResponseData.Bytes(200, "text/plain", "hello"u8.ToArray(), cacheControl: "no-cache");
                    }

                    if (req.Path == "/upload")
                    {
                        await using var ms = new MemoryStream();
                        if (req.CopyBodyToAsync is not null)
                        {
                            await req.CopyBodyToAsync(ms, token);
                        }

                        uploadedBytes = ms.ToArray();
                        return HttpResponseData.Json(200, "{\"uploaded\":true}");
                    }

                    if (req.Path == "/file")
                    {
                        req.Headers.TryGetValue("Range", out var range);
                        return HttpResponseData.File(mediaFile, "video/mp4", range);
                    }

                    if (req.Path == "/missing")
                    {
                        return HttpResponseData.File(Path.Combine(tempDir, "nope.mp4"), "video/mp4", null);
                    }

                    if (req.Path == "/sse")
                    {
                        return HttpResponseData.Sse(async (writer, writerCt) =>
                        {
                            await writer.WriteEventAsync("ping", "{\"n\":1}", writerCt);
                        });
                    }

                    return HttpResponseData.Json(404, "{\"error\":\"missing\"}");
                },
                path => path == "/upload");

            Assert.True(server.Port > 0);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

            var jsonResp = await http.GetAsync("/json", ct);
            Assert.Equal(HttpStatusCode.Accepted, jsonResp.StatusCode);
            Assert.Contains("rex_session=abc", jsonResp.Headers.GetValues("Set-Cookie").First(), StringComparison.Ordinal);

            var textResp = await http.GetAsync("/text", ct);
            Assert.Equal("hello", await textResp.Content.ReadAsStringAsync(ct));

            // Large upload exceeding the 4KB initial header buffer exercises CopyFixedBytesAsync streaming loop.
            var largePayload = new byte[80_000];
            Random.Shared.NextBytes(largePayload);
            var uploadResp = await http.PostAsync("/upload", new ByteArrayContent(largePayload), ct);
            Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
            Assert.Equal(largePayload, uploadedBytes);

            var smallPost = await http.PostAsync("/404", new StringContent("abc", Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.NotFound, smallPost.StatusCode);

            var headReq = new HttpRequestMessage(HttpMethod.Head, "/file");
            var headResp = await http.SendAsync(headReq, ct);
            Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
            Assert.Equal(16, headResp.Content.Headers.ContentLength);

            var rangeReq = new HttpRequestMessage(HttpMethod.Get, "/file");
            rangeReq.Headers.TryAddWithoutValidation("Range", "bytes=4-7");
            var rangeResp = await http.SendAsync(rangeReq, ct);
            Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
            Assert.Equal("4567", await rangeResp.Content.ReadAsStringAsync(ct));

            var badRangeReq = new HttpRequestMessage(HttpMethod.Get, "/file");
            badRangeReq.Headers.TryAddWithoutValidation("Range", "bytes=50-60");
            var badRangeResp = await http.SendAsync(badRangeReq, ct);
            Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, badRangeResp.StatusCode);

            var missingResp = await http.GetAsync("/missing", ct);
            Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

            var sseBody = await http.GetStringAsync("/sse", ct);
            Assert.Contains("event: ping", sseBody, StringComparison.Ordinal);
            Assert.Contains("data: {\"n\":1}", sseBody, StringComparison.Ordinal);

            // Empty connect+close hits head == null branch cleanly.
            using (var idle = new TcpClient())
            {
                await idle.ConnectAsync(IPAddress.Loopback, server.Port, ct);
            }

            // Truncated upload body hits EndOfStreamException + IOException handler.
            using (var truncated = new TcpClient())
            {
                await truncated.ConnectAsync(IPAddress.Loopback, server.Port, ct);
                await using var ts = truncated.GetStream();
                await ts.WriteAsync("POST /upload HTTP/1.1\r\nContent-Length: 50000\r\n\r\npartial"u8.ToArray(), ct);
                await ts.FlushAsync(ct);
            }

            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, server.Port, ct);
                await using var s = tcp.GetStream();
                await s.WriteAsync("GET /bad HTTP/1.1\r\nContent-Length: nope\r\n\r\n"u8.ToArray(), ct);
                using var sr = new StreamReader(s, Encoding.ASCII);
                var rawReply = await sr.ReadToEndAsync(ct);
                Assert.Contains("400 Bad Request", rawReply, StringComparison.Ordinal);
            }

            using (var tcpLarge = new TcpClient())
            {
                await tcpLarge.ConnectAsync(IPAddress.Loopback, server.Port, ct);
                await using var s2 = tcpLarge.GetStream();
                await s2.WriteAsync(Encoding.ASCII.GetBytes($"POST /json HTTP/1.1\r\nContent-Length: {LocalHttpServer.DefaultSmallBodyLimit + 10}\r\n\r\n"), ct);
                using var sr2 = new StreamReader(s2, Encoding.ASCII);
                var rawReply2 = await sr2.ReadToEndAsync(ct);
                Assert.Contains("413 Payload Too Large", rawReply2, StringComparison.Ordinal);
            }

            using (var tcpBadHead = new TcpClient())
            {
                await tcpBadHead.ConnectAsync(IPAddress.Loopback, server.Port, ct);
                await using var s3 = tcpBadHead.GetStream();
                await s3.WriteAsync("BAD\r\n\r\n"u8.ToArray(), ct);
                using var sr3 = new StreamReader(s3, Encoding.ASCII);
                var rawReply3 = await sr3.ReadToEndAsync(ct);
                Assert.Contains("400 Bad Request", rawReply3, StringComparison.Ordinal);
            }

            // Default isStreamingUpload=null + connection slot limit check.
            var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var capped = new LocalHttpServer(
                IPAddress.Loopback,
                0,
                async (_, _) =>
                {
                    firstEntered.TrySetResult();
                    await releaseFirst.Task;
                    return HttpResponseData.Json(200, "{\"ok\":true}");
                },
                maxConnections: 1);

            using var cappedHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{capped.Port}") };
            var firstReq = cappedHttp.GetAsync("/hold", ct);
            await firstEntered.Task.WaitAsync(ct);

            using (var second = new TcpClient())
            {
                await second.ConnectAsync(IPAddress.Loopback, capped.Port, ct);
                await using var secStream = second.GetStream();
                await secStream.WriteAsync("GET /overflow HTTP/1.1\r\n\r\n"u8.ToArray(), ct);
                var buf = new byte[16];
                try
                {
                    _ = await secStream.ReadAsync(buf, ct);
                }
                catch (IOException)
                {
                    // Connection reset confirms the slot limit closed the excess socket.
                }
            }

            releaseFirst.TrySetResult();
            var heldResp = await firstReq;
            Assert.Equal(HttpStatusCode.OK, heldResp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
