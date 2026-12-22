using System.Text;
using Rex.Media.Containers.Mp4;
using Rex.Media.IO;
using Rex.Media.Primitives;
using Rex.Media.TestKit;
using static Rex.Media.TestKit.Mp4Writer;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// MP4 files written to break the reader rather than to play: boxes nested with no end, a few bytes
/// that claim millions of samples, offsets before the start of the file and sound no speaker has.
/// </summary>
public sealed class HostileMp4Tests
{
    private static Mp4Demuxer Open(byte[] file) => new(new MemoryByteSource(file, "hostile.mp4"), CancellationToken.None);

    private static IReadOnlyList<byte[]> Samples(params int[] sizes) => [.. sizes.Select((size, i) => Enumerable.Repeat((byte)(i + 1), size).ToArray())];

    private static int Count(Mp4Demuxer demuxer)
    {
        var count = 0;
        while (demuxer.ReadPacket(CancellationToken.None) is { } packet)
        {
            packet.Dispose();
            count++;
        }

        return count;
    }

    /// <summary>The endianness box inside <paramref name="depth"/> "wave" boxes, each holding only the next.</summary>
    private static byte[] Waves(int depth)
    {
        var inner = Box("enda", U16(1));
        var bytes = new byte[(8 * depth) + inner.Length];
        for (var i = 0; i < depth; i++)
        {
            Concat(U32(bytes.Length - (8 * i)), Ascii("wave")).CopyTo(bytes, 8 * i);
        }

        inner.CopyTo(bytes, 8 * depth);
        return bytes;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(10_000, true)]
    public void WaveBoxesNestedDeeperThanFilesNestThemAreNotFollowed(int depth, bool bigEndian)
    {
        var track = new Mp4TrackSpec { SampleEntry = AudioEntry("in24", 1, 24, 8000, Waves(depth)), Samples = Samples(3, 3) };
        using var demuxer = Open(File([track]));

        Assert.Equal(bigEndian, Assert.Single(demuxer.Info.Tracks).Audio!.BigEndian);
    }

    public static TheoryData<byte[]> EntriesWithTooManyChannels => new()
    {
        AudioEntry("sowt", 33, 16, 8000),
        AudioEntry("Opus", 65_535, 16, 48_000),
        QuickTimeAudioEntry("lpcm", 2, 70_000, 16, 8000),
    };

    [Theory]
    [MemberData(nameof(EntriesWithTooManyChannels))]
    public void ATrackClaimingMoreChannelsThanAnySoundHasIsLeftOut(byte[] entry)
    {
        var good = new Mp4TrackSpec { Id = 1, SampleEntry = AudioEntry("Opus", 2, 16, 48_000), Samples = Samples(4, 4) };
        var bad = new Mp4TrackSpec { Id = 2, SampleEntry = entry, Samples = Samples(4, 4) };
        using var demuxer = Open(File([good, bad]));

        Assert.Equal(1, Assert.Single(demuxer.Info.Tracks).Id);
        Assert.Equal(2, Count(demuxer));
    }

    [Fact]
    public void AsManyChannelsAsRexplayerAcceptsStillOpen()
    {
        var track = new Mp4TrackSpec { SampleEntry = AudioEntry("sowt", AudioFormat.MaxChannels, 16, 8000), Samples = Samples(64) };
        using var demuxer = Open(File([track]));

        Assert.Equal(AudioFormat.MaxChannels, Assert.Single(demuxer.Info.Tracks).Audio!.Channels);
    }

    /// <summary>A fragment whose run describes no sample itself, claiming <paramref name="claimed"/> of them.</summary>
    private static byte[] RunOfDefaults(uint headerFlags, int claimed)
    {
        var track = new Mp4TrackSpec { SampleEntry = AudioEntry("Opus", 1, 16, 8000), Samples = [] };
        var file = FragmentedFile([track], [new Mp4Fragment(1, Samples(4)) { HeaderFlags = headerFlags, RunFlags = 0x1 }]);
        U32(claimed).CopyTo(file, Encoding.Latin1.GetString(file).LastIndexOf("trun", StringComparison.Ordinal) + 8);
        return file;
    }

    [Theory]
    // A default size: more samples of it than the whole file could hold.
    [InlineData(0x20000u | 0x8 | 0x10, 100_000)]
    [InlineData(0x20000u | 0x8 | 0x10, 49_999_999)]
    // No size at all: samples of nothing, as many as the run cares to claim.
    [InlineData(0x20000u | 0x8, 100_000)]
    public void AFewBytesClaimingMoreSamplesThanTheFileCouldHoldAddNone(uint headerFlags, int claimed)
    {
        using var demuxer = Open(RunOfDefaults(headerFlags, claimed));

        Assert.Equal(MediaTime.Zero, Assert.Single(demuxer.Info.Tracks).Duration);
        Assert.Equal(0, Count(demuxer));
    }

    [Fact]
    public void ARunOfDefaultsThatFitsTheFileIsStillRead()
    {
        using var sized = Open(RunOfDefaults(0x20000 | 0x8 | 0x10, 1));
        using var unsized = new Mp4Demuxer(new UnsizedSource(RunOfDefaults(0x20000 | 0x8 | 0x10, 1)), CancellationToken.None);

        Assert.Equal((1, 1), (Count(sized), Count(unsized)));
    }

    [Fact]
    public void AChapterTitleAtAnOffsetBeforeTheFileIsPassedOver()
    {
        static byte[] Title(string text) => Concat(U16(text.Length), Ascii(text));
        var video = new Mp4TrackSpec { Id = 1, Handler = "vide", Timescale = 25, Duration = 1, SampleEntry = VideoEntry("avc1", 64, 48), Samples = Samples(5, 5), ChapterTrack = 2 };
        var chapters = new Mp4TrackSpec { Id = 2, Handler = "text", Timescale = 25, Duration = 2, SampleEntry = Box("text", new byte[8]), Samples = [Title("Opening"), Title("Close")], WideOffsets = true };
        var file = File([video, chapters]);
        // The one chunk starts at the largest offset there is, so its second title lies past it: before zero.
        U64(long.MaxValue).CopyTo(file, Encoding.Latin1.GetString(file).LastIndexOf("co64", StringComparison.Ordinal) + 4 + 4 + 4);

        using var demuxer = Open(file);

        Assert.Empty(demuxer.Info.Chapters);
        Assert.Equal(1, Assert.Single(demuxer.Info.Tracks).Id);
    }
}
