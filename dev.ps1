# The one entry point for working on rexplayer. CI runs these same tasks. "check" is the part worth
# running before every push (build, format, test, gate, adapters); CI also runs perf, ui, smoke,
# site, packaging, the installer's update test, the Linux and Mac suites and the commit-text check,
# so only a green build on GitHub proves a change.
#
#   ./dev.ps1 help                  what every task does
#   ./dev.ps1 build                 build everything (warnings are errors)
#   ./dev.ps1 test                  the pure suite with coverage (fast; run long suites in CI)
#   ./dev.ps1 gate                  fail unless every file in tests/coverage-required.txt is fully covered
#   ./dev.ps1 adapters              the Windows adapter tests (Media Foundation, Direct3D; WASAPI has no automated test,
#                                   only the recorded run in docs/hardware-runs: CI has no audio device)
#   ./dev.ps1 perf                  the performance suite against tests/perf-baselines.json
#   ./dev.ps1 measure [-LowEnd]     the whole player measured, as published (needs FFmpeg); -LowEnd imitates a weak PC
#   ./dev.ps1 ui                    the real window, driven through UI Automation (opens windows)
#   ./dev.ps1 check                 build, format check, test, gate and adapters: the pre-push check
#   ./dev.ps1 format                fix formatting
#   ./dev.ps1 smoke                 run the published command line the way CI does
#   ./dev.ps1 lexicon <text-file>   check a file of commit messages for words this repository never uses
#   ./dev.ps1 package [-Version v]  build the installer and the portable zip into dist/
#   ./dev.ps1 site                  check the website
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Task = "help",
    [Parameter(Position = 1)]
    [string]$Argument,
    [string]$Configuration = "Release",
    [string]$Version,
    [switch]$LowEnd
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

function Invoke-Checked([string]$Command, [string[]]$Arguments) {
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Command $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

function Invoke-Build {
    Invoke-Checked dotnet @("build", "rexplayer.slnx", "-c", $Configuration, "-nologo")
}

function Invoke-Test {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $root "TestResults")
    Invoke-Checked dotnet @(
        "test", "--project", "tests/Rex.Media.Tests/Rex.Media.Tests.csproj", "-c", $Configuration, "--no-build", "--",
        "--coverage", "--coverage-output-format", "cobertura", "--coverage-output", "coverage.cobertura.xml",
        "--coverage-settings", "tests/coverage.settings.xml")
}

# Every listed file must have no uncovered line. Branch coverage is reported, not gated: switch
# expressions compile to branches no input can reach, and an exemption list for those would be noise.
function Invoke-Gate {
    $report = Get-ChildItem -Recurse -Filter coverage.cobertura.xml -Path $root | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $report) { throw "There is no coverage report; run ./dev.ps1 test first." }
    [xml]$coverage = Get-Content $report.FullName -Raw
    $required = Get-Content (Join-Path $root "tests/coverage-required.txt") |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ -and -not $_.StartsWith("#") }
    $classes = @($coverage.coverage.packages.package.classes.class)
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($name in $required) {
        $matching = @($classes | Where-Object { ([string]$_.filename).Replace('\', '/').EndsWith("/" + $name) })
        if ($matching.Count -eq 0) {
            $failures.Add("${name}: absent from the coverage report")
            continue
        }

        foreach ($class in $matching) {
            foreach ($line in @($class.lines.line | Where-Object { $_ -and [int]$_.hits -eq 0 })) {
                $failures.Add("${name}:$($line.number) is not covered")
            }
        }
    }

    $branchRate = [double]$coverage.coverage.'branch-rate'
    Write-Host ("Branch coverage across measured code: {0:P1}" -f $branchRate)
    if ($failures.Count -gt 0) {
        $failures | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" }
        throw "$($failures.Count) required line(s) are not covered."
    }

    Write-Host "All $($required.Count) required files have every line covered."
}

function Invoke-Smoke {
    # The same contract on every platform: Windows' rexplay.exe, or the Mac's rexplay (ADR-0020).
    $name, $project = if ($IsMacOS) { "rexplay", "src/Rex.Media.Cli.Mac" } else { "rexplay.exe", "src/Rex.Media.Cli" }
    $exe = Get-ChildItem -Recurse -Filter $name -Path (Join-Path $root "dist"), (Join-Path $root "$project/bin/$Configuration") -ErrorAction SilentlyContinue |
        Where-Object { -not $_.PSIsContainer -and $_.Extension -in @("", ".exe") } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $exe) { throw "rexplay.exe has not been built." }
    Write-Host "Smoke testing $($exe.FullName)"

    $lines = @(& $exe.FullName agent capabilities | Where-Object { $_ -ne "" })
    if ($LASTEXITCODE -ne 0) { throw "rexplay agent capabilities failed." }
    if ($lines.Count -ne 1) { throw "Machine mode must print exactly one line; it printed $($lines.Count)." }
    $document = $lines[0] | ConvertFrom-Json
    if (-not $document.ok -or $document.protocolVersion -ne 1) { throw "The machine protocol contract is broken." }

    $fixture = Join-Path $root "tests/fixtures/smoke/tone.wav"
    $capture = Join-Path ([System.IO.Path]::GetTempPath()) ("rexplay-smoke-" + [guid]::NewGuid().ToString("N") + ".wav")
    try {
        $played = (& $exe.FullName play $fixture --aout "wav:$capture" --json) | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or -not $played.ok -or -not $played.data.finished) { throw "rexplay play did not finish the smoke fixture." }
        if ($played.data.stats.audioSamplesPlayed -ne 8000) { throw "The smoke fixture should play 8000 samples; it played $($played.data.stats.audioSamplesPlayed)." }
        $expected = (Get-Item $fixture).Length
        $actual = (Get-Item $capture).Length
        # The fixture is 16-bit mono; the capture stores 32-bit floats: twice the data, the same header.
        if ($actual -ne (($expected - 44) * 2 + 44)) { throw "The capture is $actual bytes; it should be $((($expected - 44) * 2) + 44)." }
    }
    finally {
        Remove-Item -Force -ErrorAction SilentlyContinue $capture
    }

    Write-Host "The command line keeps its contract and plays the smoke fixture exactly."
}

# Words this repository never contains, built from character codes so this file passes its own check.
function Get-BannedWords {
    return @(
        -join ([char[]](118, 108, 99)),
        -join ([char[]](118, 105, 100, 101, 111, 108, 97, 110))
    )
}

function Invoke-Lexicon([string]$Path) {
    if (-not $Path -or -not (Test-Path $Path)) { throw "Name a text file to check, such as the PR's commit messages." }
    $text = Get-Content $Path -Raw
    foreach ($word in Get-BannedWords) {
        if ($text -and $text.IndexOf($word, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "The text names something this repository never names ($($word.Length) letters). Reword it."
        }
    }

    # Rule 7 of AGENTS.md: plain imperative English, no conventional prefixes, no co-author trailers.
    if ($text -and $text -cmatch '(?m)^(feat|fix|chore|docs|ci|CI|refactor|test|build|perf|style|revert)(\([^)\r\n]+\))?!?: ') {
        throw "A line starts with a conventional prefix ('$($Matches[0])'). Say what the change does in plain words (AGENTS.md, rule 7)."
    }
    if ($text -and $text -match '(?im)^co-authored-by:') {
        throw "The text carries a co-author trailer. Remove it: the person who opens the pull request answers for the change (AGENTS.md, rule 7)."
    }

    Write-Host "The text passes the lexicon check."
}

# Adapters to Windows are proved by integration tests against the real system components; their
# coverage is reported by the pure suite's boundary, not gated (ADR-008).
function Invoke-Adapters {
    Invoke-Checked dotnet @("test", "--project", "tests/Rex.Media.Windows.Tests/Rex.Media.Windows.Tests.csproj", "-c", $Configuration, "--no-build", "--filter-not-trait", "Category=Perf")
    # The optional models (ADR-0019) through Windows ML; tests needing a download skip cleanly without one.
    Invoke-Checked dotnet @("test", "--project", "tests/Rex.Media.Vision.Windows.Tests/Rex.Media.Vision.Windows.Tests.csproj", "-c", $Configuration, "--no-build")
}

# Measurements are noisy, so they run on their own, never in the adapters run. The lane is
# REXPLAYER_PERF_LANE (CI sets it) or this machine; REXPLAYER_WRITE_PERF=1 records new baselines.
function Invoke-Perf {
    Invoke-Checked dotnet @("test", "--project", "tests/Rex.Media.Windows.Tests/Rex.Media.Windows.Tests.csproj", "-c", $Configuration, "--no-build", "--filter-trait", "Category=Perf")
}

# The whole player as people get it (published, ahead-of-time compiled) measured by
# scripts/measure-startup.ps1 with every scenario, then the performance suite under the same
# conditions; -LowEnd runs both on an imitation of a weak computer. The report is written to
# artifacts/measure/. It runs in a process of its own, which the imitation's limits stay inside.
function Invoke-Measure {
    $app = Join-Path $root "artifacts/measure/app"
    Invoke-Checked dotnet @("publish", "src/Rex.Media.App/Rex.Media.App.csproj", "-c", $Configuration, "-o", $app, "-nologo")
    $name = if ($LowEnd) { "low-end" } else { "normal" }
    $arguments = @("-NoProfile", "-File", (Join-Path $root "scripts/measure-startup.ps1"), "-All", "-Perf", "-Exe", (Join-Path $app "rexplayer.exe"),
        "-Report", (Join-Path $root "artifacts/measure/$name.md"), "-Out", (Join-Path $root "artifacts/measure/$name.json"))
    if ($LowEnd) { $arguments += "-LowEnd" }
    Invoke-Checked pwsh $arguments
}

# The window tests open real windows one after another, so they are a task of their own.
function Invoke-Ui {
    Invoke-Checked dotnet @("test", "--project", "tests/Rex.Media.App.Tests/Rex.Media.App.Tests.csproj", "-c", $Configuration, "--no-build")
}

function Invoke-Package {
    $packageVersion = if ($Version) { $Version } else { [regex]::Match((Get-Content (Join-Path $root "Directory.Build.props") -Raw), '<Version>(.+?)</Version>').Groups[1].Value }
    Invoke-Checked powershell.exe @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $root "installer/build.ps1"), "-Version", $packageVersion)
}

switch ($Task) {
    "help" { Get-Content $MyInvocation.MyCommand.Path | Select-Object -Skip 2 -First 15 | ForEach-Object { $_ -replace '^# ?', '' } }
    "build" { Invoke-Build }
    "test" { Invoke-Test }
    "gate" { Invoke-Gate }
    "adapters" { Invoke-Adapters }
    "perf" { Invoke-Perf }
    "measure" { Invoke-Measure }
    "ui" { Invoke-Ui }
    "format" { Invoke-Checked dotnet @("format", "rexplayer.slnx", "--no-restore") }
    "check" {
        Invoke-Build
        Invoke-Checked dotnet @("format", "rexplayer.slnx", "--verify-no-changes", "--no-restore")
        Invoke-Test
        Invoke-Gate
        Invoke-Adapters
    }
    "smoke" { Invoke-Smoke }
    "lexicon" { Invoke-Lexicon $Argument }
    "package" { Invoke-Package }
    "site" {
        Invoke-Checked python @((Join-Path $root "scripts/check_site.py"))
        Invoke-Checked python @((Join-Path $root "scripts/check_release_notes.py"))
        Invoke-Checked python @((Join-Path $root "scripts/check_release_media.py"))
        Invoke-Checked python @((Join-Path $root "scripts/todo.py"), "check")
        Invoke-Checked python @((Join-Path $root "scripts/tryout.py"), "check")
        Invoke-Checked python @("-m", "unittest", "discover", "-s", (Join-Path $root "tests/todo"), "-p", "test_*.py")
        Invoke-Checked python @("-m", "unittest", "discover", "-s", (Join-Path $root "tests/tryout"), "-p", "test_*.py")
        Invoke-Checked python @("-m", "unittest", "discover", "-s", (Join-Path $root "tests/site"), "-p", "test_*.py")
    }
    default { throw "'$Task' is not a task. Run ./dev.ps1 help." }
}
