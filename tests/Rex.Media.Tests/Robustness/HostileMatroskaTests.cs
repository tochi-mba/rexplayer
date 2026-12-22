using Rex.Media.Containers.Matroska;
using Rex.Media.Primitives;
using Rex.Media.Tests.Containers;
using static Rex.Media.TestKit.EbmlWriter;
using Id = Rex.Media.Containers.Matroska.MatroskaId;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// Matroska files written to break the reader rather than to play: nesting with no end, and
/// positions so large that adding to them wraps round to before the start of the file.
/// </summary>
public sealed class HostileMatroskaTests
{
    private const ulong Largest = 0x7FFF_FFFF_FFFF_FFFF;

    private static byte[] Sound(byte value = 1) => MatroskaCraftedTests.Cluster(0, MatroskaCraftedTests.Simple(1, 0, true, value));

    private static MatroskaDemuxer Open(params byte[][] segment) => MatroskaDemuxerTests.Open(MatroskaCraftedTests.Mkv(segment));

    private static byte[] FirstPacket(MatroskaDemuxer demuxer)
    {
        using var packet = demuxer.ReadPacket(CancellationToken.None)!;
        return packet.Data.Span.ToArray();
    }

    [Fact]
    public void ChaptersNestedWithoutEndAreReadOnlySixteenDeep()
    {
        // Ten thousand chapters, each of unknown size and so each holding all the ones after it.
        var nested = Enumerable.Repeat<byte[]>([0xB6, 0xFF], 10_000).SelectMany(atom => atom).ToArray();
        using var demuxer = Open(MatroskaCraftedTests.Tracks(MatroskaCraftedTests.PcmTrack()), Element(Id.Chapters, Element(Id.EditionEntry, nested)), Sound());

        Assert.Equal(16, demuxer.Info.Chapters.Count);
        Assert.Equal([1], FirstPacket(demuxer));
    }

    [Fact]
    public void ChaptersNestedAsDeepAsFilesReallyNestThemAreAllRead()
    {
        var atom = Element(Id.ChapterAtom, UInt(Id.ChapterTimeStart, 16_000_000_000));
        for (var depth = 15; depth >= 1; depth--)
        {
            atom = Element(Id.ChapterAtom, UInt(Id.ChapterTimeStart, (ulong)depth * 1_000_000_000), atom);
        }

        using var demuxer = Open(MatroskaCraftedTests.Tracks(MatroskaCraftedTests.PcmTrack()), Element(Id.Chapters, Element(Id.EditionEntry, atom)), Sound());

        Assert.Equal(Enumerable.Range(1, 16).Select(second => MediaTime.FromSeconds(second)), demuxer.Info.Chapters.Select(chapter => chapter.Start));
    }

    [Fact]
    public void ASeekHeadPointingBeyondAnyFileIsPassedOver()
    {
        var head = Element(Id.SeekHead, Element(Id.Seek, UInt(Id.SeekId, Id.Tags), UInt64(Id.SeekPosition, Largest)));
        using var demuxer = Open(head, MatroskaCraftedTests.Tracks(MatroskaCraftedTests.PcmTrack()), Sound());

        Assert.Empty(demuxer.Info.Metadata);
        Assert.Equal([1], FirstPacket(demuxer));
    }

    [Fact]
    public void ACuePointingBeyondAnyFileIsLeftOutAndSeekingWalksTheClusters()
    {
        var positions = Element(Id.CueTrackPositions, UInt(Id.CueTrack, 1), UInt64(Id.CueClusterPosition, Largest));
        var cues = Element(Id.Cues, Element(Id.CuePoint, UInt(Id.CueTime, 0), positions));
        using var demuxer = Open(MatroskaCraftedTests.Tracks(MatroskaCraftedTests.PcmTrack()), cues, Sound(7));

        demuxer.Seek(MediaTime.FromSeconds(1), CancellationToken.None);

        Assert.Equal([7], FirstPacket(demuxer));
    }

    [Fact]
    public void AClusterTimestampOfUnknownSizeIndexesAtZero()
    {
        // The cluster's first child says it is a timestamp of unknown size, which no timestamp can be.
        var cluster = Element(Id.Cluster, [0xE7, 0xFF], MatroskaCraftedTests.Simple(1, 0, true, 1));
        using var demuxer = Open(MatroskaCraftedTests.Tracks(MatroskaCraftedTests.PcmTrack()), cluster, MatroskaCraftedTests.Cluster(50, MatroskaCraftedTests.Simple(1, 0, true, 2)));

        demuxer.Seek(MediaTime.FromSeconds(0.02), CancellationToken.None);

        Assert.Equal([2], MatroskaDemuxerTests.ReadAll(demuxer).Select(packet => packet.Data.Span[0]));
    }

    [Fact]
    public void MoreChannelsThanAnySoundHasAreHeldToTheMostRexplayerAccepts()
    {
        var track = Element(
            Id.TrackEntry,
            UInt(Id.TrackNumber, 1),
            UInt(Id.TrackType, 2),
            Text(Id.CodecId, "A_PCM/INT/LIT"),
            Element(Id.Audio, Float(Id.SamplingFrequency, 8000), UInt(Id.Channels, 60), UInt(Id.BitDepth, 16)));
        using var demuxer = Open(MatroskaCraftedTests.Tracks(track), Sound());

        var audio = Assert.Single(demuxer.Info.Tracks).Audio!;

        Assert.Equal((AudioFormat.MaxChannels, 2 * AudioFormat.MaxChannels), (audio.Channels, audio.BlockAlign));
    }
}
