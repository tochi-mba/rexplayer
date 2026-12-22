using Rex.Media.AppCore;
using Rex.Media.Codecs.Aac;
using Rex.Media.Codecs.H264;
using Rex.Media.Codecs.Hevc;
using Rex.Media.Codecs.Video;
using Rex.Media.IO;
using Rex.Media.Primitives;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Robustness;

/// <summary>
/// The fuzzing targets on known inputs: every seed, every input the nightly fuzzer kept in
/// tests/fixtures/corpus/&lt;target&gt; (minimised crashes go there once fixed), and degenerate bytes.
/// Each must succeed or be refused cleanly. The parsers of codec headers have no fixture folder of
/// their own, so their real inputs are cut here from the media fixtures that hold them: without
/// those, only the degenerate bytes would run and every parser would stop at its first check.
/// </summary>
public sealed class FuzzRegressionTests
{
    public static TheoryData<string> Targets => [.. FuzzTargets.All.Keys];

    /// <summary>The seeds for a target and what the fuzzer found for it.</summary>
    private static IEnumerable<string> Inputs(string target)
    {
        var folders = FuzzTargets.All[target].Seeds.Select(seed => $"tests/fixtures/{seed}/").Append($"tests/fixtures/corpus/{target}/");
        return RepoPaths.SourceFiles().Where(path => folders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal)) && !path.EndsWith(".json", StringComparison.Ordinal) && !path.EndsWith(".framemd5", StringComparison.Ordinal));
    }

    private static readonly byte[][] Degenerate = [[], [0], [0xFF], [0, 0, 1], [1, 0, 0, 0, 0, 0, 0], new byte[64], Enumerable.Repeat((byte)0xFF, 64).ToArray()];

    private static byte[] Fixture(string path) => File.ReadAllBytes(RepoPaths.Combine("tests", "fixtures", path));

    /// <summary>The codec configuration a container carries for its first track of a kind.</summary>
    private static byte[] CodecPrivate(string path, MediaKind kind)
    {
        using var source = new MemoryByteSource(Fixture(path), path);
        using var demuxer = MediaRegistries.Demuxers().Open(source, CancellationToken.None);
        return demuxer.Info.FirstTrack(kind)!.CodecPrivate;
    }

    /// <summary>The first NAL unit of a raw video stream that the test picks out.</summary>
    private static byte[] Unit(string path, Func<byte, bool> wanted)
    {
        var stream = Fixture(path);
        return NalUnits.SplitAnnexB(stream).Select(range => stream[range]).First(unit => wanted(unit[0]));
    }

    /// <summary>An ADTS header as an encoder writes it: AAC-LC, 44.1 kHz, stereo, no CRC, one block.</summary>
    private static byte[] Adts(int frameLength) =>
        [0xFF, 0xF1, 0x50, (byte)(0x80 | (frameLength >> 11)), (byte)(frameLength >> 3), (byte)((frameLength << 5) | 0x1F), 0xFC];

    /// <summary>
    /// Real inputs for the targets that have no seed folder, and whether the target's parser reads
    /// one all the way through: an input it turns away early exercises no more than the degenerate bytes.
    /// </summary>
    private static readonly Dictionary<string, (Func<byte[][]> Inputs, Func<byte[], bool> ReadsThrough)> HeaderInputs = new(StringComparer.Ordinal)
    {
        ["aac-config"] = (
            () => [CodecPrivate("mp4/h264-aac.mp4", MediaKind.Audio), CodecPrivate("mkv/h264-aac-subtitles.mkv", MediaKind.Audio), AacConfig.Build(2, 48_000, 6)],
            bytes => AacConfig.TryParse(bytes, out var config) && config.SampleRate > 0),
        ["adts"] = (
            () => [Adts(7), Adts(371), [.. Adts(8191), .. new byte[32]]],
            bytes => AdtsHeader.TryParse(bytes, out var header) && header is { SampleRate: 44_100, ChannelConfiguration: 2 }),
        ["avc-config"] = (
            () => [CodecPrivate("mp4/h264-aac.mp4", MediaKind.Video), CodecPrivate("mkv/h264-aac-subtitles.mkv", MediaKind.Video), CodecPrivate("mp4/h264-rotated.mov", MediaKind.Video)],
            bytes => AvcConfig.Parse(bytes).Sequence() is { Width: > 0 }),
        ["hevc-config"] = (
            () => [CodecPrivate("video/hevc-in-mp4.mp4", MediaKind.Video), CodecPrivate("video/hevc-main10-hdr.mp4", MediaKind.Video)],
            bytes => HevcConfig.Parse(bytes).Sequence() is { Width: > 0 }),
        ["h264-sps"] = (
            () => [.. new[] { "h264-baseline", "h264-gray", "h264-high-420", "h264-high422-10bit-interlaced", "h264-high444-scaling" }.Select(name => Unit($"video/{name}.h264", first => (first & 0x1F) == 7))],
            bytes => H264Sps.TryParse(bytes, out var info) && info.Width > 0),
        ["hevc-sps"] = (
            () => [.. new[] { "hevc-main", "hevc-main10-hdr", "hevc-444-layers", "hevc-field" }.Select(name => Unit($"video/{name}.hevc", first => HevcSps.TypeOf(first) == HevcSps.NalType))],
            bytes => HevcSps.TryParse(bytes, out var info) && info.Width > 0),
        ["annex-b"] = (
            () => [Fixture("video/h264-baseline.h264"), Fixture("video/hevc-main.hevc")],
            bytes => NalUnits.SplitAnnexB(bytes).Count > 3),
    };

    [Theory]
    [MemberData(nameof(Targets))]
    [Capability("SEC-01")]
    public void EveryKnownInputSucceedsOrIsRefusedCleanly(string target)
    {
        var real = 0;
        foreach (var path in Inputs(target))
        {
            FuzzTargets.Run(target, File.ReadAllBytes(RepoPaths.Combine(path)));
            real++;
        }

        foreach (var input in HeaderInputs.TryGetValue(target, out var built) ? built.Inputs() : [])
        {
            FuzzTargets.Run(target, input);

            // Cut short and with a bit flipped, the same input reaches the checks deep inside the parser.
            FuzzTargets.Run(target, input[..(input.Length / 2)]);
            FuzzTargets.Run(target, [.. input[..^1], (byte)(input[^1] ^ 0x55)]);
            real++;
        }

        foreach (var degenerate in Degenerate)
        {
            FuzzTargets.Run(target, degenerate);
        }

        Assert.True(real > 0, $"The {target} target ran on degenerate bytes alone: give it a seed folder or real inputs here.");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void ATargetWithoutASeedFolderHasInputsItsParserReadsThrough(string target)
    {
        if (FuzzTargets.All[target].Seeds.Length > 0)
        {
            Assert.DoesNotContain(target, HeaderInputs.Keys);
            Assert.NotEmpty(Inputs(target));
            return;
        }

        var (inputs, readsThrough) = HeaderInputs[target];

        Assert.All(inputs(), input => Assert.True(readsThrough(input), $"{target} turned away an input of {input.Length} bytes that was meant to be real."));
        Assert.All(Degenerate, input => Assert.False(Refusing(() => readsThrough(input)), $"{target} read {input.Length} degenerate bytes through, so they are not degenerate."));
    }

    /// <summary>Whether the parser reads the input through; a clean refusal counts as not.</summary>
    private static bool Refusing(Func<bool> reads)
    {
        try
        {
            return reads();
        }
        catch (MediaFormatException)
        {
            return false;
        }
    }

    [Fact]
    [Capability("SEC-01")]
    public void TheNightlyJobFuzzesEveryTargetWithItsSeeds()
    {
        // A target the nightly job does not name is never fuzzed, whatever SECURITY.md says.
        var nightly = File.ReadAllLines(RepoPaths.Combine(".github", "workflows", "fuzz.yml"))
            .Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^\s+'(?<name>[a-z0-9-]+)' = @\((?<seeds>[^)]*)\)\s*$"))
            .Where(match => match.Success)
            .ToDictionary(
                match => match.Groups["name"].Value,
                match => string.Join(',', match.Groups["seeds"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(seed => seed.Trim('\''))),
                StringComparer.Ordinal);

        Assert.Equal(
            FuzzTargets.All.OrderBy(target => target.Key, StringComparer.Ordinal).Select(target => $"{target.Key}: {string.Join(',', target.Value.Seeds)}"),
            nightly.OrderBy(target => target.Key, StringComparer.Ordinal).Select(target => $"{target.Key}: {target.Value}"));
    }

    [Fact]
    public void TheDemuxTargetIsSeededFromEveryMediaFixture()
    {
        Assert.Contains(Inputs("demux"), path => path.EndsWith(".mkv", StringComparison.Ordinal));
        Assert.Contains(Inputs("demux"), path => path.EndsWith(".mp3", StringComparison.Ordinal));
    }
}
