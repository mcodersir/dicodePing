using System.Net.WebSockets;
using Xunit;

namespace ServiceLib.Tests;

public class DesktopResourceEfficiencyTests
{
    [Fact]
    public async Task HttpResponseAndRequestBodiesAreDisposedAfterCompletedUse()
    {
        using var handler = new TrackingHttpHandler();
        using var client = new HttpClient(handler);
        var helper = new HttpClientHelper(client);
        Assert.Equal("fixture", await helper.TryGetAsync("https://example.test/fixture", TestContext.Current.CancellationToken));
        var fields = new Dictionary<string, string> { ["value"] = "fixture" };
        await helper.PutAsync("https://example.test/fixture", fields);
        await helper.PatchAsync("https://example.test/fixture", fields);
        await helper.DeleteAsync("https://example.test/fixture");
        Assert.Equal(4, handler.Responses.Count);
        Assert.All(handler.Responses, response => Assert.True(response.Disposed));
        Assert.Equal(2, handler.RequestBodies.Count);
        foreach (var requestBody in handler.RequestBodies)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await requestBody.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task SingboxMessagesRetainAllContentIncludingSplitUtf8AndLargeFrames()
    {
        var token = TestContext.Current.CancellationToken;
        var buffer = new byte[1024];
        using var single = new FixtureWebSocket([(Encoding.UTF8.GetBytes("""{"up":123,"down":456}"""), true, WebSocketMessageType.Text)]);
        Assert.Equal("""{"up":123,"down":456}""", await StatisticsSingboxService.ReadTrafficMessageAsync(single, buffer, token));

        var content = new string('x', 1023) + "دیکد پینگ" + new string('y', 1500);
        var bytes = Encoding.UTF8.GetBytes(content);
        // Split a multibyte Persian character across the 1024-byte boundary.
        var frames = bytes.Chunk(1024).Select((part, i) => (part,
            (i + 1) * 1024 >= bytes.Length, WebSocketMessageType.Text)).ToArray();
        using var fragmented = new FixtureWebSocket(frames);
        Assert.Equal(content, await StatisticsSingboxService.ReadTrafficMessageAsync(fragmented, buffer, token));

        using var closed = new FixtureWebSocket([(Encoding.UTF8.GetBytes("partial"), false, WebSocketMessageType.Text),
            (Array.Empty<byte>(), true, WebSocketMessageType.Close)]);
        Assert.Null(await StatisticsSingboxService.ReadTrafficMessageAsync(closed, buffer, token));
    }

    [Fact]
    public void XrayCumulativeCountsRetainLegacyFallbacksAndReduceAllocations()
    {
        const string mixed = """
            {"stats":{"outbound":{
                "proxy":{"uplink":2048,"downlink":4097},
                "proxy2":{"Uplink":1024,"Downlink":1024},
                "proxy3":"{\"uplink\":3072,\"downlink\":4096}",
                "proxy_bad":{"uplink":"invalid","downlink":100},
                "direct":{"uplink":5120,"downlink":6144},
                "block":{"uplink":100000000,"downlink":100000000}
            }}}
            """;
        var totals = StatisticsXrayService.ReadCumulativeCounters(mixed)!;
        Assert.Equal(6, totals.ProxyUp);
        Assert.Equal(9, totals.ProxyDown);
        Assert.Equal(5, totals.DirectUp);
        Assert.Equal(6, totals.DirectDown);
        Assert.Null(StatisticsXrayService.ReadCumulativeCounters("{}"));

        var outbounds = new JsonObject();
        for (var i = 0; i < 12; i++)
            outbounds["proxy" + i] = new JsonObject { ["uplink"] = 1024L * i, ["downlink"] = 4096L * i };
        var fixture = new JsonObject { ["stats"] = new JsonObject { ["outbound"] = outbounds } }.ToJsonString();
        ServerSpeedItem Legacy()
        {
            var result = new ServerSpeedItem();
            var source = JsonUtils.Deserialize<V2rayMetricsVars>(fixture)!;
            foreach (var key in source.stats!.outbound!.Keys.Cast<string>())
            {
                var old = JsonUtils.Deserialize<V2rayMetricsVarsLink>(source.stats.outbound[key]?.ToString());
                if (old is null) continue;
                result.ProxyUp += old.uplink / 1024;
                result.ProxyDown += old.downlink / 1024;
            }
            return result;
        }
        var expected = Legacy();
        var actual = StatisticsXrayService.ReadCumulativeCounters(fixture)!;
        Assert.Equal(expected.ProxyUp, actual.ProxyUp);
        Assert.Equal(expected.ProxyDown, actual.ProxyDown);

        // Warm both parsing paths before measuring the exact same synthetic report.
        for (var i = 0; i < 5; i++) { _ = Legacy(); _ = StatisticsXrayService.ReadCumulativeCounters(fixture); }
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++) _ = Legacy();
        var legacyBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++) _ = StatisticsXrayService.ReadCumulativeCounters(fixture);
        var currentBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        TestContext.Current.TestOutputHelper?.WriteLine($"40 samples, 12 outbounds: previous={legacyBytes} B current={currentBytes} B");
        Assert.True(currentBytes < legacyBytes, $"Expected less allocation: previous={legacyBytes}, current={currentBytes}");
    }

    [Fact]
    public void QrFileAndMirroredImageDecodeWithoutLeavingNativeObjects()
    {
        const string value = "https://example.test/fixture#دیکد";
        var encoded = QRCodeUtils.GenQRCode(value)!;
        var filename = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(filename, encoded);
            Assert.Equal(value, QRCodeUtils.ParseBarcode(filename));
            using var bitmap = SkiaSharp.SKBitmap.Decode(encoded);
            using var mirrored = new SkiaSharp.SKBitmap(bitmap.Width, bitmap.Height);
            using var canvas = new SkiaSharp.SKCanvas(mirrored);
            canvas.Translate(bitmap.Width, 0);
            canvas.Scale(-1, 1);
            canvas.DrawBitmap(bitmap, 0, 0, new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Nearest));
            canvas.Flush();
            using var image = SkiaSharp.SKImage.FromBitmap(mirrored);
            using var bytes = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            Assert.Equal(value, QRCodeUtils.ParseBarcode(bytes.ToArray()));
            Assert.Null(QRCodeUtils.ParseBarcode(new byte[] { 1, 2, 3 }));
        }
        finally { File.Delete(filename); }
    }

    private sealed class TrackingContent() : StringContent("fixture")
    {
        public bool Disposed { get; private set; }
        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class TrackingHttpHandler : HttpMessageHandler
    {
        public List<TrackingContent> Responses { get; } = [];
        public List<HttpContent> RequestBodies { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null) RequestBodies.Add(request.Content);
            var content = new TrackingContent();
            Responses.Add(content);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class FixtureWebSocket(IEnumerable<(byte[] Bytes, bool IsFinal, WebSocketMessageType Type)> frames) : WebSocket
    {
        private readonly Queue<(byte[] Bytes, bool IsFinal, WebSocketMessageType Type)> _frames = new(frames);
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = _frames.Dequeue();
            frame.Bytes.AsSpan().CopyTo(buffer.AsSpan());
            return Task.FromResult(new WebSocketReceiveResult(frame.Bytes.Length, frame.Type, frame.IsFinal));
        }
    }
}
