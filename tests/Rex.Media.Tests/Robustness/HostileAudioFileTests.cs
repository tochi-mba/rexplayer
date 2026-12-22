using System.Buffers.Binary;
using Rex.Media.Containers.Flac;
using Rex.Media.Containers.Image;
using Rex.Media.Containers.Mpeg;
using Rex.Media.Containers.Ogg;
using Rex.Media.IO;
using Rex.Media.Primitives;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// MPEG audio, FLAC, Ogg and picture files written to break the reader rather than to play: frames
/// with no length, positions that wrap round to before the file, and times no clock can count to.
/// </summary>
public sealed class HostileAudioFileTests
{
    private const ulong Largest = 0x7FFF_FFFF_FFFF_FFFF;

    private static FlacDemuxer OpenFlac(byte[] file) => new(new MemoryByteSource(file, "hostile.flac"), CancellationToken.None);

    private static int[][] Tone(int samples, int rate = 44_100) => [FlacBuilder.Tone(samples, 16, 440, rate)];

    private static byte[] U64(ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        return bytes;
    }

    [Fact]
    public void FreeFormatFramesTooFarApartToMeasureAreRefused()
    {
        // The first header of the constant-rate fixture with its bitrate removed, which makes it
        // free-format: its length is the distance to the next header, here farther than any frame is long.
        var fixture = File.ReadAllBytes(RepoPaths.Combine("tests/fixtures/mp3/stereo-44k-128k-cbr.mp3"));
        var header = fixture[(20 + 417)..(20 + 417 + 4)];
        header[2] &= 0x0F;
        byte[] file = [.. header, .. new byte[20_000], .. header, .. new byte[20_000]];

        var error = Assert.Throws<MediaFormatException>(() => new MpegAudioDemuxer(new MemoryByteSource(file, "hostile.mp3"), CancellationToken.None));

        Assert.Contains("free-format", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFlacSeekPointBeyondAnyFileIsPassedOver()
    {
        // One seek point: sample zero, at the largest offset there is, sixteen samples long.
        var builder = new FlacBuilder { RawBlocks = [(3, [.. U64(0), .. U64(Largest), 0, 16])] };
        using var demuxer = OpenFlac(builder.Build(Tone(10_000)));

        demuxer.Seek(MediaTime.FromSamples(5000, 44_100), CancellationToken.None);
        using var packet = demuxer.ReadPacket(CancellationToken.None)!;

        Assert.Equal(MediaTime.FromSamples(4 * 1152, 44_100), packet.Pts);
    }

    [Fact]
    public void AFlacCueSheetTrackLaterThanAnyClockCountsToCostsOnlyTheChapters()
    {
        var builder = new FlacBuilder { CueTracks = [(long.MaxValue, 1)] };
        using var demuxer = OpenFlac(builder.Build(Tone(3000)));

        using var packet = demuxer.ReadPacket(CancellationToken.None)!;

        Assert.Empty(demuxer.Info.Chapters);
        Assert.Equal(MediaTime.Zero, packet.Pts);
    }

    [Fact]
    public void AFlacFrameNumberedLaterThanAnyClockCountsToIsRefused()
    {
        // One sample a second, so that the largest frame number there is lies beyond any time.
        var builder = new FlacBuilder { SampleRate = 1, RateFromStreamInfo = true, BlockSize = 4096 };
        var file = builder.Build(Tone(4096, 1));
        var frame = (int)builder.FirstFrameOffset;
        // The frame number follows the four fixed bytes; frame zero is one byte and the largest number is six.
        byte[] header = [.. file[frame..(frame + 4)], 0xFD, 0xBF, 0xBF, 0xBF, 0xBF, 0xBF];
        byte[] hostile = [.. file[..frame], .. header, (byte)Crc.Crc8Flac.Compute(header), .. file[(frame + 6)..]];
        using var demuxer = OpenFlac(hostile);

        var error = Assert.Throws<MediaFormatException>(() => demuxer.ReadPacket(CancellationToken.None));

        Assert.Contains("later than rexplayer can count to", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0x8000_0000u)]
    public void AVorbisStreamWithAnImpossibleSampleRateIsRefused(uint rate)
    {
        var file = File.ReadAllBytes(RepoPaths.Combine("tests/fixtures/ogg/vorbis.ogg"));
        // The first page holds the identification header alone: 27 bytes of page header, one of
        // lacing, then the packet, whose sample rate is twelve bytes in.
        var page = file.AsSpan(0, 27 + 1 + file[27]);
        BinaryPrimitives.WriteUInt32LittleEndian(page[(28 + 12)..], rate);
        page.Slice(22, 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(page[22..], Crc.Crc32Ogg.Compute(page));

        var error = Assert.Throws<MediaFormatException>(() => new OggDemuxer(new MemoryByteSource(file, "hostile.ogg"), CancellationToken.None));

        Assert.Contains("impossible sample rate", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureBoxClaimingTheLargestSizeThereIsHoldsNothing()
    {
        byte[] ftyp = [0, 0, 0, 20, .. "ftypheic"u8, 0, 0, 0, 0, .. "mif1"u8];
        byte[] meta = [0, 0, 0, 1, .. "meta"u8, .. U64(Largest), 0, 0, 0, 0, 0, 0, 0, 0];

        Assert.Equal((0, 0), PictureFormats.SizeOf(PictureFormat.Heif, [.. ftyp, .. meta]));
    }
}
