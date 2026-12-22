using Rex.Media.Subtitles;

namespace Rex.Media.Tests.Robustness;

/// <summary>Subtitle files whose numbers are too large to be times: those lines are passed over, the rest kept.</summary>
public sealed class HostileSubtitleTests
{
    private static string[] Texts(string file) => [.. SubtitleFile.Parse(file).Cues.Select(cue => cue.Text)];

    [Fact]
    public void MicroDvdFrameNumbersBeyondAnyFilmAreSkipped()
    {
        var cues = Texts("""
            {10}{20}kept
            {99999999999999999999999999}{20}start too long to be a number
            {30}{99999999999999999999999999}end too long to be a number
            {900000000000000000}{900000000000000100}further than time is counted
            {40}{50}also kept
            """);

        Assert.Equal(["kept", "also kept"], cues);
    }

    [Fact]
    public void AMicroDvdRateSoSmallThatTimesOverflowLeavesNoCues()
    {
        Assert.Empty(Texts("""
            {1}{1}1e-300
            {10}{20}a year per frame
            """));
    }

    [Fact]
    public void Mpl2TimesBeyondAnyFilmAreSkipped()
    {
        var cues = Texts("""
            [10][20]kept
            [99999999999999999999999999][20]start too long
            [900000000000000000][900000000000000100]further than time is counted
            [30][99999999999999999999999999]end too long
            [40][50]also kept
            """);

        Assert.Equal(["kept", "also kept"], cues);
    }

    [Fact]
    public void SamiTimesBeyondAnyFilmAreSkipped()
    {
        var document = SubtitleFile.Parse("""
            <SAMI><BODY>
            <SYNC Start=1000><P>kept
            <SYNC Start=99999999999999999999999999><P>too long to be a number
            <SYNC Start=900000000000000000><P>further than time is counted
            <SYNC Start=2000><P>&nbsp;
            </BODY></SAMI>
            """);

        var cue = Assert.Single(document.Cues);
        Assert.Equal((TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)), (cue.Start, cue.End));
    }

    [Theory]
    [InlineData("999999999:00:00,000 --> 999999999:00:01,000")]
    [InlineData("00:00:99999999999999999999999999999999,000 --> 00:00:05,000")]
    [InlineData("00:00:01,000 --> 2000000000:2000000000:05,000")]
    public void SubRipTimesBeyondAnyFilmAreSkipped(string times)
    {
        var cues = Texts($"""
            1
            00:00:01,000 --> 00:00:02,000
            kept

            2
            {times}
            too far

            3
            00:00:03,000 --> 00:00:04,000
            also kept
            """);

        Assert.Equal(["kept", "also kept"], cues);
    }
}
