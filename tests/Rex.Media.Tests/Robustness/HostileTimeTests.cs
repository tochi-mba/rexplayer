using Rex.Media.Primitives;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// Times are made from numbers files state, so a count too large for any clock is a damaged file's
/// doing and is refused as damage, not left to stop the program as an arithmetic fault would.
/// </summary>
public sealed class HostileTimeTests
{
    [Fact]
    public void ACountBeyondAnyClockIsRefusedAsDamage()
    {
        var fromTimebase = Assert.Throws<MediaFormatException>(() => MediaTime.FromTimebase(long.MaxValue, new Rational(1, 1)));
        var fromSamples = Assert.Throws<MediaFormatException>(() => MediaTime.FromSamples(long.MinValue, 1));

        Assert.Contains("later than rexplayer can count to", fromTimebase.Message, StringComparison.Ordinal);
        Assert.Equal(fromTimebase.Message, fromSamples.Message);
    }

    [Fact]
    public void TheLargestCountAClockHoldsIsStillATime()
    {
        Assert.Equal(new MediaTime(long.MaxValue), MediaTime.FromTimebase(long.MaxValue, MediaTime.Timebase));
        Assert.Equal(new MediaTime(long.MaxValue / 10_000_000 * 10_000_000), MediaTime.FromSamples(long.MaxValue / 10_000_000, 1));
    }
}
