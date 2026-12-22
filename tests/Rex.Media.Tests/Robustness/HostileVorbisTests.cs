using Rex.Media.Codecs.Vorbis;
using Rex.Media.Primitives;
using Rex.Media.Tests.Codecs;

namespace Rex.Media.Tests.Robustness;

/// <summary>Vorbis headers a few bytes long that once hung the player or took all its memory.</summary>
public sealed class HostileVorbisTests
{
    /// <summary>A codebook whose entries all have one length, written as a single ordered run: a few bytes, however many entries.</summary>
    private static VorbisWriter OrderedBook(VorbisWriter w, int entries) =>
        w.Bits(0x564342, 24).Bits(1, 16).Bits(entries, 24).Flag(true).Bits(VorbisCodebook.Ilog(entries) - 1, 5)
            .Bits(entries, VorbisCodebook.Ilog(entries)).Bits(0, 4);

    [Fact]
    public async Task ACodebookWithoutDimensionsIsRefusedInsteadOfHangingTheOpen()
    {
        // No dimensions: the size of the value table was sought by a loop that never ended.
        var book = new VorbisWriter().Codebook(0, [1, 1], lookupType: 1).Bits(0, 32).Bits(0, 32).Bits(0, 4).Flag(false).Bits(0, 64).ToArray();

        var open = Task.Run(() => Assert.Throws<MediaFormatException>(() => new VorbisCodebook(new VorbisBits(book))), TestContext.Current.CancellationToken);
        var refused = await open.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Contains("no dimensions", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOrderedCodebookWithMoreEntriesThanAnyRealSetupIsRefused()
    {
        var book = OrderedBook(new VorbisWriter(), VorbisCodebook.MaxEntries + 1).Bits(0, 64).ToArray();

        var refused = Assert.Throws<MediaFormatException>(() => new VorbisCodebook(new VorbisBits(book)));

        Assert.Contains("than any real stream", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACodebookWithinTheLimitButWithMoreEntriesThanItsHeaderHasBitsIsRefused()
    {
        var book = new VorbisWriter().Bits(0x564342, 24).Bits(1, 16).Bits(1000, 24).Flag(false).Flag(false).Bits(0, 64).ToArray();

        var refused = Assert.Throws<MediaFormatException>(() => new VorbisCodebook(new VorbisBits(book)));

        Assert.Contains("than its header has bits", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManyLargeCodebooksAreRefusedTogetherThoughEachIsAllowedAlone()
    {
        // Two books that each fit the limit, but not both: 256 of them in three kilobytes took gigabytes.
        var entries = (VorbisCodebook.MaxEntries / 2) + 1;
        var alone = OrderedBook(new VorbisWriter(), entries).Bits(0, 64).ToArray();
        var setup = new VorbisWriter().Header(5).Bits(1, 8);
        var together = OrderedBook(OrderedBook(setup, entries), entries).Bits(0, 64).ToArray();

        Assert.Equal(entries, new VorbisCodebook(new VorbisBits(alone)).Entries);
        var refused = Assert.Throws<MediaFormatException>(() =>
            VorbisSetup.FromCodecPrivate(VorbisWriter.Laced(VorbisWriter.Identification(), VorbisWriter.Comment(), together)));
        Assert.Contains("than any real stream", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASampleRateTooLargeToCountIsRefused()
    {
        // 0x80000000 hertz read as a negative rate.
        var headers = VorbisWriter.Laced(VorbisWriter.Identification(sampleRate: int.MinValue), VorbisWriter.Comment(), VorbisCraftedTests.Setup());

        Assert.Throws<MediaFormatException>(() => VorbisSetup.FromCodecPrivate(headers));
    }
}
