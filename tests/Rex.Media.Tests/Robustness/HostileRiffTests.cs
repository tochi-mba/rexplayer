using System.Buffers.Binary;
using System.Text;
using Rex.Media.Containers.Riff;
using Rex.Media.IO;
using Rex.Media.Primitives;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// AVI, AU and WAV files written to break the reader rather than to play: lists nested with no
/// end, a few bytes that claim gigabytes, and lengths no clock can count to.
/// </summary>
public sealed class HostileRiffTests
{
    private static AviDemuxer OpenAvi(byte[] file) => new(new MemoryByteSource(file, "hostile.avi"), CancellationToken.None);

    private static byte[] Sized(string id, params byte[][] parts)
    {
        var body = parts.SelectMany(part => part).ToArray();
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)body.Length);
        return [.. Encoding.ASCII.GetBytes(id), .. size, .. body, .. new byte[body.Length & 1]];
    }

    private static byte[] List(string type, params byte[][] children) => Sized("LIST", [Encoding.ASCII.GetBytes(type), .. children]);

    private static byte[] VideoStream(uint scale = 1, uint rate = 25, uint length = 1, int width = 320, int height = 240)
    {
        var header = new byte[56];
        "vidsXVID"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), scale);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(32), length);
        var format = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(format, 40);
        BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(8), height);
        "XVID"u8.CopyTo(format.AsSpan(16));
        return List("hdrl", List("strl", Sized("strh", header), Sized("strf", format)));
    }

    private static byte[] Avi(byte[] header, byte[] movie) => Sized("RIFF", "AVI "u8.ToArray(), header, movie);

    /// <summary>A frame inside <paramref name="depth"/> record lists inside the movie data.</summary>
    private static byte[] NestedMovie(int depth)
    {
        var inner = Sized("00dc", [9, 8, 7]);
        for (var i = 0; i < depth; i++)
        {
            inner = List("rec ", inner);
        }

        return List("movi", inner);
    }

    [Fact]
    public void ListsNestedAsDeepAsRexplayerAcceptsStillGiveTheirFrames()
    {
        using var avi = OpenAvi(Avi(VideoStream(), NestedMovie(7)));

        using var packet = avi.ReadPacket(CancellationToken.None)!;

        Assert.Equal([9, 8, 7], packet.Data.Span.ToArray());
    }

    [Theory]
    [InlineData(8)]
    [InlineData(400)]
    public void ListsNestedDeeperInTheMovieDataAreRefused(int depth)
    {
        var error = Assert.Throws<MediaFormatException>(() => OpenAvi(Avi(VideoStream(), NestedMovie(depth))));

        Assert.Contains("nests lists deeper", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A small file whose one frame says it is <paramref name="claimed"/> bytes long.</summary>
    private static byte[] AviWithAFrameClaiming(uint claimed)
    {
        var file = Avi(VideoStream(), List("movi", Sized("00dc", [1, 2, 3, 4])));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(file.Length - 8), claimed);
        return file;
    }

    [Fact]
    public void AFrameClaimingMoreBytesThanTheFileHoldsIsRefusedBeforeAnyAreRead()
    {
        using var avi = OpenAvi(AviWithAFrameClaiming(1 << 20));

        var error = Assert.Throws<MediaFormatException>(() => avi.ReadPacket(CancellationToken.None));

        Assert.Contains("runs past the end of the file", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFrameClaimingGigabytesIsPassedOver()
    {
        using var avi = OpenAvi(AviWithAFrameClaiming(0x7FFF_FFF0));

        Assert.Null(avi.ReadPacket(CancellationToken.None));
    }

    [Fact]
    public void AStreamLongerThanAnyClockCountsToIsRefused()
    {
        var file = Avi(VideoStream(scale: uint.MaxValue, rate: 1, length: uint.MaxValue), List("movi", Sized("00dc", [1])));

        var error = Assert.Throws<MediaFormatException>(() => OpenAvi(file));

        Assert.Contains("later than rexplayer can count to", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureSizeOfTheMostNegativeNumberOpensAsTheLargestSize()
    {
        using var avi = OpenAvi(Avi(VideoStream(width: int.MinValue, height: int.MinValue), List("movi", Sized("00dc", [1]))));

        var video = Assert.Single(avi.Info.Tracks).Video!;

        Assert.Equal((int.MaxValue, int.MaxValue), (video.Width, video.Height));
    }

    private static byte[] Au(uint dataOffset, int length)
    {
        var bytes = new byte[length];
        ".snd"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), dataOffset);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), uint.MaxValue);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), 8000);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), 1);
        return bytes;
    }

    [Theory]
    [InlineData(uint.MaxValue)]
    [InlineData(24u + 200)]
    public void AnAuAnnotationLongerThanTheFileIsRefused(uint dataOffset)
    {
        var error = Assert.Throws<MediaFormatException>(() => new AuDemuxer(new MemoryByteSource(Au(dataOffset, 100), "hostile.au"), CancellationToken.None));

        Assert.Contains("impossible", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAuAnnotationOfMegabytesIsRefusedWhenTheLengthIsNotKnown()
    {
        var error = Assert.Throws<MediaFormatException>(() => new AuDemuxer(new UnsizedSource(Au(24 + (1 << 20) + 1, 100)), CancellationToken.None));

        Assert.Contains("impossible", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAuAnnotationThatFitsIsStillRead()
    {
        var file = Au(24 + 4, 24 + 4 + 16);
        "note"u8.CopyTo(file.AsSpan(24));
        using var sized = new AuDemuxer(new MemoryByteSource(file, "plain.au"), CancellationToken.None);
        using var unsized = new AuDemuxer(new UnsizedSource(file), CancellationToken.None);

        Assert.Equal(("note", "note"), (sized.Info.Metadata[MetadataKeys.Comment], unsized.Info.Metadata[MetadataKeys.Comment]));
    }

    [Fact]
    public void AGrowingWavWhoseDeclaredLengthNoClockCountsToIsRefused()
    {
        var file = WavBuilder.Pcm(8000, 1, 16, new byte[1600]).Riff("RF64").Build();
        // The 64-bit data size, after the chunk's name and size and the 64-bit RIFF size.
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(Encoding.Latin1.GetString(file).IndexOf("ds64", StringComparison.Ordinal) + 8 + 8), 0x7FFF_FFFF_FFFF_FFFF);

        using var whole = new WavDemuxer(new MemoryByteSource(file, "whole.wav"), CancellationToken.None);
        var error = Assert.Throws<MediaFormatException>(() => new WavDemuxer(new StillGrowingSource(file), CancellationToken.None));

        Assert.Equal(MediaTime.FromMilliseconds(100), whole.Info.Duration);
        Assert.Contains("later than rexplayer can count to", error.Message, StringComparison.Ordinal);
    }
}
