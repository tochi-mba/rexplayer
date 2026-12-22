using Rex.Media.Codecs.Software.Gif;
using Rex.Media.Primitives;

namespace Rex.Media.Tests.Robustness;

/// <summary>GIF pictures that state a size far beyond their screen, which once took two gigabytes each.</summary>
public sealed class HostileGifTests
{
    [Theory]
    [InlineData(65535, 65535)]
    [InlineData(4, 4)]
    public void APictureWithMorePixelsThanItsScreenIsRefused(int width, int height)
    {
        var track = new TrackInfo { Id = 1, Codec = CodecId.Gif, CodecPrivate = [.. "GIF89a"u8, 3, 0, 3, 0, 0, 0, 0], Video = new VideoTrackInfo { Width = 3, Height = 3 } };
        using var decoder = new GifDecoder(track);
        byte[] picture = [0x21, 0xF9, 4, 0, 0, 0, 0, 0, 0x2C, 0, 0, 0, 0, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0, 2, 0];
        var frames = new List<VideoFrame>();

        var refused = Assert.Throws<MediaFormatException>(() =>
            decoder.Decode(Packet.Create(1, MediaBuffer.CopyOf(picture), MediaTime.Zero, MediaTime.Zero, MediaTime.Zero, true), frames));

        Assert.Contains("larger than its screen", refused.Message, StringComparison.Ordinal);
        Assert.Empty(frames);
    }
}
