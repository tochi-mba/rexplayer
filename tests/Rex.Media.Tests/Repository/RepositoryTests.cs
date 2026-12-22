using System.Text.RegularExpressions;
using System.Xml.Linq;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Repository;

/// <summary>
/// Rules about the repository itself. Each one exists because breaking it would be easy and
/// silent: a name the project must never carry, a file that grows past the point anyone reads it,
/// a parser with no specification behind it, a script nobody reviews.
/// </summary>
public sealed partial class RepositoryTests
{
    private static readonly string[] SourceExtensions =
    [
        ".cs", ".xaml", ".ps1", ".py", ".js", ".mjs", ".css", ".html", ".md", ".yml", ".yaml",
        ".json", ".iss", ".hlsl", ".csproj", ".props", ".targets", ".slnx", ".svg",
    ];

    /// <summary>Script files a reviewer has read. Anything else that executes is a surprise.</summary>
    private static readonly string[] AllowedScripts =
    [
        "dev.ps1",
        "installer/build.ps1",
        "installer/prepare-upgrade.ps1",
        "installer/update-test.ps1",
        "scripts/build-screenshot-review.py",
        "scripts/check-screenshot-repeatability.ps1",
        "scripts/check_site.py",
        "scripts/effect-contact-sheets.ps1",
        "scripts/make-fixtures.ps1",
        "scripts/make-icon.ps1",
        "scripts/measure-beats.ps1",
        "scripts/measure-startup.ps1",
        "scripts/verify-mac-bundle.py",
        "site/app.js",
        "tests/site/app.test.mjs",
        "tests/site/pages.spec.js",
        "tests/site/serve.py",
        "tests/site/test_check_site.py",
        "tests/site/test_screenshot_review.py",
        "tests/site/test_verify_mac_bundle.py",
        "playwright.config.js",
        "playwright.live.config.js",
        "scripts/check_release_media.py",
        "scripts/check_release_notes.py",
        "tests/site/pages.live.spec.js",
        "tests/site/test_release_media.py",
        "tests/site/test_release_notes.py",
        "scripts/todo.py",
        "scripts/tryout.py",
        "tests/todo/test_todo.py",
        "tests/tryout/test_tryout.py",
    ];

    /// <summary>Folders whose every source file implements a published format and must say which.</summary>
    private static readonly string[] SpecificationFolders =
    [
        "src/Rex.Media.Containers/",
        "src/Rex.Media.Codecs.Software/",
        "src/Rex.Media.Subtitles/",
        "src/Rex.Media.Library/Playlists/",
        "src/Rex.Media.Net/",
        "src/Rex.Media.Cast/",
        "src/Rex.Media.Discs/",
    ];

    [Fact]
    public void NoTrackedFileNamesTheBannedProducts()
    {
        var problems = new List<string>();
        foreach (var path in RepoPaths.SourceFiles())
        {
            foreach (var word in Lexicon.Find(path))
            {
                problems.Add($"{path}: the path contains a banned word ({word.Length} letters)");
            }

            if (Lexicon.IsBinary(path))
            {
                foreach (var word in Lexicon.FindInBinary(File.ReadAllBytes(RepoPaths.Combine(path))))
                {
                    problems.Add($"{path}: the bytes contain a banned word ({word.Length} letters)");
                }

                continue;
            }

            if (!Lexicon.IsCheckedText(path))
            {
                continue;
            }

            var text = File.ReadAllText(RepoPaths.Combine(path));
            foreach (var word in Lexicon.Find(text))
            {
                problems.Add($"{path}: the text contains a banned word ({word.Length} letters)");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void BinaryMediaIsSearchedForTheLongWordOnly()
    {
        var org = Lexicon.Banned.Single(w => w.Length == 8);
        var product = Lexicon.Banned.Single(w => w.Length == 3);

        Assert.Single(Lexicon.FindInBinary(System.Text.Encoding.Latin1.GetBytes("\u0001http://www." + org.ToUpperInvariant() + ".org\u00FF")));
        Assert.Empty(Lexicon.FindInBinary(System.Text.Encoding.Latin1.GetBytes("\u0001" + product + "\u00FF")));
        Assert.True(Lexicon.IsBinary("tests/fixtures/mp4/clip.mov"));
        Assert.False(Lexicon.IsCheckedText("tests/fixtures/mp4/clip.mov"));
    }

    [Theory]
    [InlineData("plain words", false)]
    [InlineData("a valcano and a velocity", false)]
    [InlineData("libXYZ", true)]
    [InlineData("FooXyzBar", true)]
    [InlineData("XYZ", true)]
    [InlineData("the XYZ player", true)]
    [InlineData("PRODUCER-ORG", true)]
    [InlineData("producerorg.org", true)]
    public void TheLexiconCatchesEveryCasingAndIdentifier(string sample, bool expected)
    {
        var text = sample
            .Replace("XYZ", Lexicon.Banned[0].ToUpperInvariant(), StringComparison.Ordinal)
            .Replace("Xyz", char.ToUpperInvariant(Lexicon.Banned[0][0]) + Lexicon.Banned[0][1..], StringComparison.Ordinal)
            .Replace("PRODUCER-ORG", Lexicon.Banned[1].ToUpperInvariant(), StringComparison.Ordinal)
            .Replace("producerorg", Lexicon.Banned[1], StringComparison.Ordinal);

        Assert.Equal(expected, Lexicon.Find(text).Any());
    }

    [Theory]
    [InlineData("site/index.html", true)]
    [InlineData("tests/fixtures/media/wav/pcm/clip.wav", false)]
    [InlineData("package-lock.json", false)]
    [InlineData("assets/rexplayer.ico", false)]
    public void TheLexiconSkipsOnlyBinariesAndTheLockfile(string path, bool checkedText)
    {
        Assert.Equal(checkedText, Lexicon.IsCheckedText(path));
    }

    [Fact]
    public void NoSourceFileExceedsOneThousandLines()
    {
        var tooLong = SourceFiles()
            .Where(path => !path.StartsWith("docs/capability-matrix", StringComparison.Ordinal))
            .Select(path => (path, lines: File.ReadLines(RepoPaths.Combine(path)).Count()))
            .Where(file => file.lines > 1000)
            .Select(file => $"{file.path}: {file.lines} lines")
            .ToList();

        Assert.True(tooLong.Count == 0, "Split these files by area:" + Environment.NewLine + string.Join(Environment.NewLine, tooLong));
    }

    [Fact]
    public void NoTrackedTextContainsAnEmDash()
    {
        // House style: a middle dot or a plain dash, never an em dash, in code, text and UI strings.
        var offenders = SourceFiles()
            .Where(Lexicon.IsCheckedText)
            .Where(path => File.ReadAllText(RepoPaths.Combine(path)).Contains((char)0x2014))
            .ToList();

        Assert.True(offenders.Count == 0, "Replace the em dash in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void NoFileHardCodesSomeonesHomeFolder()
    {
        var offenders = SourceFiles()
            .Where(path => !path.Equals("tests/Rex.Media.Tests/Repository/RepositoryTests.cs", StringComparison.Ordinal))
            .Where(path => UserPath().IsMatch(File.ReadAllText(RepoPaths.Combine(path))))
            .ToList();

        Assert.True(offenders.Count == 0, "Use an environment variable or a relative path in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void OnlyReviewedScriptsExist()
    {
        var scripts = RepoPaths.SourceFiles()
            .Where(path => path.EndsWith(".ps1", StringComparison.Ordinal)
                || path.EndsWith(".py", StringComparison.Ordinal)
                || path.EndsWith(".mjs", StringComparison.Ordinal)
                || path.EndsWith(".js", StringComparison.Ordinal)
                || path.EndsWith(".bat", StringComparison.Ordinal)
                || path.EndsWith(".cmd", StringComparison.Ordinal)
                || path.EndsWith(".sh", StringComparison.Ordinal))
            .Where(path => !AllowedScripts.Contains(path, StringComparer.Ordinal))
            .ToList();

        Assert.True(scripts.Count == 0, "Add these to the allowlist in RepositoryTests once reviewed: " + string.Join(", ", scripts));
    }

    [Fact]
    public void EveryFormatImplementationCitesItsSpecification()
    {
        var missing = RepoPaths.SourceFiles()
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => SpecificationFolders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal)))
            .Where(path => !File.ReadLines(RepoPaths.Combine(path)).Take(30).Any(line => line.TrimStart().StartsWith("// Spec:", StringComparison.Ordinal)))
            .ToList();

        Assert.True(missing.Count == 0, "Add a '// Spec:' line naming the standard and clause to: " + string.Join(", ", missing));
    }

    /// <summary>The projects where native declarations and pointers live: Windows' and the Mac's interop (ADR-0008, ADR-0021).</summary>
    private static readonly string[] InteropProjects = ["src/Rex.Media.Interop/", "src/Rex.Media.Interop.Mac/"];

    [Fact]
    public void UnsafeCodeLivesOnlyInInteropAndListedKernels()
    {
        var allowed = File.ReadAllLines(RepoPaths.Combine("tests", "unsafe-allowlist.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', 2)[0])
            .ToHashSet(StringComparer.Ordinal);
        var offenders = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !InteropProjects.Any(project => path.StartsWith(project, StringComparison.Ordinal)))
            .Where(path => !allowed.Contains(path))
            .Where(path => UnsafeKeyword().IsMatch(File.ReadAllText(RepoPaths.Combine(path))))
            .ToList();

        Assert.True(offenders.Count == 0, "Move unsafe code to Rex.Media.Interop, or list the kernel with its bounds argument in tests/unsafe-allowlist.txt: " + string.Join(", ", offenders));
    }

    [Fact]
    public void NativeCallsLiveOnlyInInterop()
    {
        var offenders = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !InteropProjects.Any(project => path.StartsWith(project, StringComparison.Ordinal)))
            .Where(path => NativeImport().IsMatch(File.ReadAllText(RepoPaths.Combine(path))))
            .ToList();

        Assert.True(offenders.Count == 0, "Declare native entry points in Rex.Media.Interop: " + string.Join(", ", offenders));
    }

    [Fact]
    public void NoWorkIsLeftUnticketed()
    {
        var offenders = SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) || path.StartsWith("tests/", StringComparison.Ordinal))
            .Where(path => !path.Equals("tests/Rex.Media.Tests/Repository/RepositoryTests.cs", StringComparison.Ordinal))
            .Where(path => UnticketedMarker().IsMatch(File.ReadAllText(RepoPaths.Combine(path))))
            .ToList();

        Assert.True(offenders.Count == 0, "Name an issue (TODO(#12): ...) or finish the work in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void TheNewestChangelogEntryIsTheBuildVersion()
    {
        var version = XDocument.Load(RepoPaths.Combine("Directory.Build.props")).Descendants("Version").Single().Value;
        // Changes not yet released collect under one "## Unreleased" heading at the top, which the
        // release renames to its version.
        var lines = File.ReadAllLines(RepoPaths.Combine("CHANGELOG.md"))
            .Where(line => line.StartsWith("## ", StringComparison.Ordinal))
            .ToList();
        Assert.DoesNotContain("## Unreleased", lines.Skip(1));
        var headings = lines
            .SkipWhile(line => line == "## Unreleased")
            .Select(line => ChangelogHeading().Match(line))
            .ToList();

        Assert.NotEmpty(headings);
        Assert.All(headings, heading => Assert.True(heading.Success, "Headings read '## X.Y.Z - YYYY-MM-DD'."));
        Assert.Equal(version, headings[0].Groups["version"].Value);
        var versions = headings.Select(h => Version.Parse(h.Groups["version"].Value)).ToList();
        Assert.Equal(versions.OrderDescending(), versions);
    }

    [Fact]
    public void TheChangelogsOpeningWordsStayAboveEveryVersion()
    {
        // A version's section is its release notes and its "What's new": the changelog's own
        // opening words, once pushed down by a new section, were showing in 0.18.0's.
        var lines = File.ReadAllLines(RepoPaths.Combine("CHANGELOG.md"));
        var opening = Array.FindIndex(lines, line => line.StartsWith("Every version of rexplayer", StringComparison.Ordinal));
        var firstVersion = Array.FindIndex(lines, line => line.StartsWith("## ", StringComparison.Ordinal));

        Assert.InRange(opening, 1, firstVersion);
    }

    [Fact]
    public void ContinuousDeliveryNeverRewritesARelease()
    {
        foreach (var workflow in new[] { ".github/workflows/ci.yml", ".github/workflows/release.yml" })
        {
            var text = File.ReadAllText(RepoPaths.Combine(workflow));
            Assert.DoesNotContain("--clobber", text, StringComparison.Ordinal);
            Assert.DoesNotContain("gh release upload", text, StringComparison.Ordinal);
            Assert.Contains("gh release create", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProductPackagesAreOnlyTheOnesTheDependencyRecordAllows()
    {
        var packages = XDocument.Load(RepoPaths.Combine("Directory.Packages.props"));
        var product = packages.Descendants("ItemGroup")
            .Single(group => (string?)group.Attribute("Label") == "Product")
            .Elements("PackageVersion")
            .Select(element => (string)element.Attribute("Include")!)
            .Order(StringComparer.Ordinal);

        // ADR-0019 adds Windows ML, the part of the Windows App SDK that runs downloaded model weights;
        // ADR-0023 adds Whisper.net, which runs downloaded speech models.
        Assert.Equal(["Microsoft.Windows.CsWin32", "Microsoft.WindowsAppSDK", "Microsoft.WindowsAppSDK.ML", "Whisper.net", "Whisper.net.Runtime"], product);

        // Whisper.net is referenced by the speech adapter alone.
        var whisperUsers = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".csproj", StringComparison.Ordinal))
            .Where(path => XDocument.Load(RepoPaths.Combine(path)).Descendants("PackageReference").Any(reference => ((string?)reference.Attribute("Include"))?.StartsWith("Whisper.net", StringComparison.Ordinal) == true))
            .ToList();
        Assert.Equal(["src/Rex.Media.Speech/Rex.Media.Speech.csproj"], whisperUsers);

        // Windows ML is referenced by the vision adapter alone; the app reaches it through the SDK.
        var mlUsers = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".csproj", StringComparison.Ordinal))
            .Where(path => XDocument.Load(RepoPaths.Combine(path)).Descendants("PackageReference").Any(reference => (string?)reference.Attribute("Include") == "Microsoft.WindowsAppSDK.ML"))
            .ToList();
        Assert.Equal(["src/Rex.Media.Vision.WindowsML/Rex.Media.Vision.WindowsML.csproj"], mlUsers);

        var testOnly = packages.Descendants("ItemGroup")
            .Single(group => (string?)group.Attribute("Label") == "Test")
            .Elements("PackageVersion")
            .Select(element => (string)element.Attribute("Include")!)
            .ToHashSet(StringComparer.Ordinal);
        var leaks = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".csproj", StringComparison.Ordinal))
            .SelectMany(path => XDocument.Load(RepoPaths.Combine(path)).Descendants("PackageReference").Select(reference => (path, package: (string)reference.Attribute("Include")!)))
            .Where(item => testOnly.Contains(item.package))
            .Select(item => $"{item.path} uses {item.package}")
            .ToList();

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine, leaks));

        // Nothing slips past the two lists: every version lives in a group labelled Product or Test,
        // every package a product project references is on the Product list, and no project names
        // a version of its own.
        var unlabelled = packages.Descendants("PackageVersion")
            .Where(element => (string?)element.Parent!.Attribute("Label") is not ("Product" or "Test"))
            .Select(element => (string)element.Attribute("Include")!)
            .ToList();
        Assert.True(unlabelled.Count == 0, "Move these into the Product or Test group of Directory.Packages.props: " + string.Join(", ", unlabelled));

        var allowed = product.ToHashSet(StringComparer.Ordinal);
        var projects = RepoPaths.SourceFiles()
            .Where(path => path.EndsWith("proj", StringComparison.Ordinal) || path.EndsWith(".props", StringComparison.Ordinal) || path.EndsWith(".targets", StringComparison.Ordinal))
            .Select(path => (path, references: XDocument.Load(RepoPaths.Combine(path)).Descendants("PackageReference").ToList()))
            .ToList();
        var unlisted = projects
            .Where(project => project.path.StartsWith("src/", StringComparison.Ordinal))
            .SelectMany(project => project.references.Select(reference => (project.path, package: (string?)reference.Attribute("Include") ?? (string?)reference.Attribute("Update") ?? "")))
            .Where(item => !allowed.Contains(item.package))
            .Select(item => $"{item.path} uses {item.package}")
            .ToList();
        Assert.True(unlisted.Count == 0, "Product projects may reference only the Product packages (ADR-0002): " + string.Join(Environment.NewLine, unlisted));

        var ownVersions = projects
            .SelectMany(project => project.references
                .Where(reference => reference.Attribute("Version") is not null || reference.Attribute("VersionOverride") is not null
                    || reference.Element("Version") is not null || reference.Element("VersionOverride") is not null)
                .Select(reference => $"{project.path} sets its own version of {(string?)reference.Attribute("Include")}"))
            .ToList();
        Assert.True(ownVersions.Count == 0, "Versions live in Directory.Packages.props alone: " + string.Join(Environment.NewLine, ownVersions));

        // Dependabot merges the test group by itself and never the product group, so every product
        // package must fall in the product group, and the test group must exclude the same names.
        var dependabot = File.ReadAllLines(RepoPaths.Combine(".github", "dependabot.yml")).Select(line => line.Trim()).ToList();
        string[] Patterns(string key, int nth) => [.. dependabot.Where(line => line.StartsWith(key + ":", StringComparison.Ordinal)).ElementAt(nth)
            .Split('[', ']')[1].Split(',').Select(pattern => pattern.Trim().Trim('"'))];
        var merged = Patterns("patterns", 0);
        var escaped = allowed
            .Where(package => !merged.Any(pattern => pattern.EndsWith('*') ? package.StartsWith(pattern[..^1], StringComparison.Ordinal) : package == pattern))
            .ToList();
        Assert.True(escaped.Count == 0, "Dependabot would merge these product packages without a person: " + string.Join(", ", escaped));
        Assert.Equal(merged, Patterns("exclude-patterns", 0));
        Assert.Contains("!startsWith(github.event.workflow_run.head_branch, 'dependabot/nuget/product')", File.ReadAllText(RepoPaths.Combine(".github", "workflows", "dependabot-merge.yml")), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryProjectIsInTheLayoutTable()
    {
        // AGENTS.md's layout table is where a newcomer, human or agent, learns what each project is for.
        var layout = File.ReadAllText(RepoPaths.Combine("AGENTS.md"));
        var missing = RepoPaths.SourceFiles()
            .Where(path => path.EndsWith(".csproj", StringComparison.Ordinal))
            .Select(path => path[..path.LastIndexOf('/')])
            .Where(folder => !layout.Contains($"| `{folder}` |", StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0, "Add these to the Layout table in AGENTS.md: " + string.Join(", ", missing));
    }

    [Fact]
    public void ExemptFilesHoldNothingToCover()
    {
        // A file is excused from the coverage list only while it declares and does nothing: an
        // interface member with a body, an initialiser or a statement is a line a test must reach.
        var exempt = File.ReadAllLines(RepoPaths.Combine("tests", "coverage-exempt.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', 2)[0])
            .ToList();
        var bodies = new List<string>();
        foreach (var name in exempt)
        {
            var paths = RepoPaths.SourceFiles().Where(path => path.StartsWith("src/", StringComparison.Ordinal) && Path.GetFileName(path) == name).ToList();
            Assert.True(paths.Count > 0, $"tests/coverage-exempt.txt lists {name}, which is not a source file.");
            foreach (var path in paths)
            {
                var code = string.Join('\n', File.ReadAllLines(RepoPaths.Combine(path)).Select(line => line.TrimStart()).Where(line => !line.StartsWith("//", StringComparison.Ordinal)));
                if (ExecutableCode().IsMatch(code))
                {
                    bodies.Add(path);
                }
            }
        }

        Assert.True(bodies.Count == 0, "These hold code to cover; move them to tests/coverage-required.txt: " + string.Join(", ", bodies));
    }

    [Fact]
    public void EveryPortableSourceFileIsOnTheCoverageList()
    {
        var listed = File.ReadAllLines(RepoPaths.Combine("tests", "coverage-required.txt"))
            .Concat(File.ReadAllLines(RepoPaths.Combine("tests", "coverage-exempt.txt")))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', 2)[0])
            .ToHashSet(StringComparer.Ordinal);
        var portableProjects = RepoPaths.SourceFiles()
            .Where(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".csproj", StringComparison.Ordinal))
            .Where(path => !XDocument.Load(RepoPaths.Combine(path)).Descendants("TargetFramework").Any())
            .Select(path => path[..(path.LastIndexOf('/') + 1)])
            .ToList();

        var missing = RepoPaths.SourceFiles()
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) && portableProjects.Any(project => path.StartsWith(project, StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .Where(name => !listed.Contains(name!))
            .ToList();

        Assert.True(missing.Count == 0, "Add these to tests/coverage-required.txt: " + string.Join(", ", missing));
    }

    private static IEnumerable<string> SourceFiles() =>
        RepoPaths.SourceFiles().Where(path => SourceExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));

    [GeneratedRegex(@"[A-Z]:\\Users\\|/home/\w+|/Users/\w+/")]
    private static partial Regex UserPath();

    [GeneratedRegex(@"=>|\breturn\b|\bnew\b|\bthrow\b")]
    private static partial Regex ExecutableCode();

    [GeneratedRegex(@"\bunsafe\b")]
    private static partial Regex UnsafeKeyword();

    [GeneratedRegex(@"\[(LibraryImport|DllImport|ComImport)\b")]
    private static partial Regex NativeImport();

    [GeneratedRegex(@"\b(TODO|FIXME|HACK)\b(?!\(#\d+\))")]
    private static partial Regex UnticketedMarker();

    [GeneratedRegex(@"^## (?<version>\d+\.\d+\.\d+) - \d{4}-\d{2}-\d{2}$")]
    private static partial Regex ChangelogHeading();
}
