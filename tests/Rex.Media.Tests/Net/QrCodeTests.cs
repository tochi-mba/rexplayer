using Rex.Media.Net;

namespace Rex.Media.Tests.Net;

public sealed class QrCodeTests
{
    [Fact]
    public void EncodesVersionsOneThroughTenWithFindersTimingAndSvg()
    {
        var payloads = new[]
        {
            "hi", // v1
            new string('a', 20), // v2
            new string('b', 35), // v3
            new string('c', 50), // v4
            new string('d', 75), // v5
            new string('e', 95), // v6
            new string('f', 115), // v7
            new string('g', 135), // v8
            new string('h', 165), // v9
            new string('k', 200), // v10
        };

        for (var i = 0; i < payloads.Length; i++)
        {
            var qr = QrCode.Encode(payloads[i]);
            Assert.Equal(i + 1, qr.Version);
            Assert.Equal((qr.Version * 4) + 17, qr.Size);
            // Dark finder corners
            Assert.True(qr[0, 0]);
            Assert.True(qr[qr.Size - 1, 0]);
            Assert.True(qr[0, qr.Size - 1]);
            // Dark module at (8, 4*version + 9)
            Assert.True(qr[8, (4 * qr.Version) + 9]);
        }

        var urlQr = QrCode.Encode("http://192.168.1.42:45870/?token=0123456789abcdef0123456789abcdef");
        var svg = urlQr.ToSvg(quietZone: 2, darkColor: "#111111", lightColor: "#fefefe");
        Assert.StartsWith("<svg ", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#fefefe\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#111111\"", svg, StringComparison.Ordinal);
        Assert.EndsWith("</svg>", svg, StringComparison.Ordinal);

        Assert.Throws<ArgumentNullException>(() => QrCode.Encode(null!));
        Assert.Throws<ArgumentException>(() => QrCode.Encode(string.Empty));
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('z', 220)));
        Assert.Throws<ArgumentOutOfRangeException>(() => urlQr.ToSvg(-1));
    }
}
