using System.Text.RegularExpressions;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Repository;

/// <summary>
/// The Mac library shots are compared with tests/mac-library-screenshots.sha256 on the Mac CI lane,
/// and a shot with no approved hash there is saved for review and passes. That is right for the Mac
/// test, which has much else to prove, but it leaves an unapproved shot looking like a checked one.
/// This test says so on every platform: it is skipped, by name, for as long as any shot is unapproved.
/// </summary>
public sealed partial class MacScreenshotBaselineTests
{
    [GeneratedRegex(@"CaptureLibraryScreenshot\(pipe, ""(?<name>[a-z-]+)""")]
    private static partial Regex Shot();

    [Fact]
    public void EveryMacLibraryShotHasAnApprovedBaseline()
    {
        var shots = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("tests/Rex.Media.Tests/AppCore/MacApp", StringComparison.Ordinal))
            .SelectMany(path => Shot().Matches(File.ReadAllText(RepoPaths.Combine(path))).Select(match => "mac-library-" + match.Groups["name"].Value + ".png"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var lines = File.ReadLines(RepoPaths.Combine("tests", "mac-library-screenshots.sha256")).Where(line => !line.StartsWith('#') && line.Length > 0).ToList();

        // The Mac test takes these shots; if none is found the pattern above has gone stale.
        Assert.NotEmpty(shots);
        Assert.All(lines, line => Assert.Matches("^[0-9a-f]{64}  mac-library-[a-z-]+\\.png$", line));
        Assert.All(lines, line => Assert.Contains(line[66..], shots));

        var unapproved = shots.Where(shot => !lines.Any(line => line.EndsWith("  " + shot, StringComparison.Ordinal))).ToList();
        Assert.SkipWhen(unapproved.Count > 0, "No approved baseline in tests/mac-library-screenshots.sha256, so the Mac lane compares nothing for: " + string.Join(", ", unapproved));
    }
}
