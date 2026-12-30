# Quality gate: the one command that runs what a reviewer would otherwise check by hand.
#
# WHY THIS EXISTS. The repo has real gates - ParserTests (headless checks incl. source lints),
# CrashPathTests, .editorconfig code style, build-clean requirements, and the coexistence smoke -
# but they were run individually, from memory, and CI ran none of them. A gate nobody can name is a
# gate that gets skipped. Checks never reformat files; only their full evidence logs are written.
#
# Usage (from the repo root):
#   powershell -File tools\quality-gate.ps1                    # tests + repo-wide format verify
#   powershell -File tools\quality-gate.ps1 -FormatChanged     # format check only the working diff
#   powershell -File tools\quality-gate.ps1 -Build             # + Windows canary/stable rebuild
#   powershell -File tools\quality-gate.ps1 -AdminE2E          # + published-App Chrome E2E
#   powershell -File tools\quality-gate.ps1 -AdminE2E -AdminE2EProductionLike # + Production profile
#   powershell -File tools\quality-gate.ps1 -Build -Android    # + android (needs JavaSdkDirectory)
#   powershell -File tools\quality-gate.ps1 -Smoke             # + coexistence smoke (publishes: slow)
#   powershell -File tools\quality-gate.ps1 -Quick             # tests only (what the pre-commit hook runs)
#
# Exit code is 0 only when every selected step passed. ASCII on purpose: Windows PowerShell 5.1
# reads a BOM-less UTF-8 .ps1 as ANSI, which corrupts em-dashes into a string delimiter and breaks
# the parse mid-file. That cost an hour once (see the coexistence smoke's history).

param (
    [switch]$Build,
    [switch]$Android,
    [switch]$Smoke,
    [switch]$AdminE2E,
    [switch]$AdminE2EProductionLike,
    [switch]$Quick,
    [switch]$SkipFormat,
    [switch]$FormatChanged,
    [switch]$WebTests,
    [string]$JavaSdkDirectory = $(if ($env:MOSTAQLK_JAVA_SDK) { $env:MOSTAQLK_JAVA_SDK } elseif ($env:JAVA_HOME) { $env:JAVA_HOME } else { "" }),
    [int]$SoakSeconds = 30
)

$ErrorActionPreference = "Stop"
if ($AdminE2EProductionLike -and -not $AdminE2E) {
    throw "-AdminE2EProductionLike requires -AdminE2E."
}

$repo = Split-Path $PSScriptRoot -Parent
Set-Location $repo

$target = "net11.0-windows10.0.19041.0"
$logDirectory = Join-Path $repo "scratch\quality-gate"
$resultsDirectory = Join-Path $logDirectory "quality-gate-results"
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
if (Test-Path $resultsDirectory) {
    Remove-Item -LiteralPath $resultsDirectory -Recurse -Force
}
New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null
# Script scope: a plain `$results += ...` inside Invoke-Step creates a function-local copy, the
# summary then reports "0 steps" and a failing suite still exits 0. That is the worst possible way
# for a gate to be wrong - green on the surface, checking nothing.
$results = New-Object System.Collections.ArrayList

function Invoke-Step {
    param([string]$Name, [scriptblock]$Body)

    Write-Host ""
    Write-Host "=== $Name ===" -ForegroundColor Cyan
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ok = $true
    $safeName = $Name -replace "[^A-Za-z0-9]+", "-"
    $stepLog = Join-Path $logDirectory "quality-gate-$safeName.log"
    $output = @()
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        # A native nonzero exit and a PowerShell failure are separate signals. Require both to be
        # successful; otherwise a missing command or a non-terminating cmdlet error can leave a
        # stale zero LASTEXITCODE behind and make the gate report a false PASS.
        $ErrorActionPreference = "Stop"
        $global:LASTEXITCODE = 0
        $output = @(& $Body 2>&1)
        $commandSucceeded = $?
        $exitCode = $LASTEXITCODE
        [System.IO.File]::WriteAllText($stepLog, ($output -join [Environment]::NewLine), [System.Text.UTF8Encoding]::new($false))
        if ($null -eq $exitCode -or $exitCode -ne 0 -or -not $commandSucceeded) { $ok = $false }
        if ($ok) {
            $output | Where-Object {
                $_ -match "TOTAL:|ALL .*PASSED|Build succeeded|Warning\(s\)|Error\(s\)|PASSED|FAIL |Passed!|Failed!|error |warning "
            } | ForEach-Object { Write-Host $_ }
        } else {
            $output | ForEach-Object { Write-Host $_ }
        }
    } catch {
        $ok = $false
        $message = "step threw: $_"
        Write-Host "  $message" -ForegroundColor Red
        try {
            $failureLines = @($output) + @($message)
            [System.IO.File]::WriteAllText($stepLog, ($failureLines -join [Environment]::NewLine), [System.Text.UTF8Encoding]::new($false))
        } catch { }
    } finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    $sw.Stop()
    [void]$script:results.Add([pscustomobject]@{ Step = $Name; Passed = $ok; Seconds = [int]$sw.Elapsed.TotalSeconds })
    if (-not $ok) { Write-Host "  FAILED ($([int]$sw.Elapsed.TotalSeconds)s); full log: $stepLog" -ForegroundColor Red }
    else { Write-Host "  passed ($([int]$sw.Elapsed.TotalSeconds)s)" -ForegroundColor Green }
}

# XAML Styler (xstyler) is the rustfmt-equivalent for MAUI XAML across MostaqlK.Maui.Shared,
# apps/desktop, and apps/mobile: config lives in apps/desktop/xamlstyler.json, and the local
# dotnet tool lives in apps/desktop/.config/dotnet-tools.json.
# -p is passive/verify mode: nonzero exit when any file would be reformatted. obj/bin are
# excluded because they hold generated XAML that is never source.
function Invoke-XamlStylerVerify {
    param([string[]]$Files)

    Push-Location (Join-Path $repo "apps\desktop")
    try {
        dotnet tool restore
        if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed for apps/desktop (exit $LASTEXITCODE)" }
        if ($Files) {
            $targets = @($Files | ForEach-Object { Join-Path $repo ($_ -replace '/', '\') })
            dotnet xstyler -f ($targets -join ',') -c xamlstyler.json -p -l Minimal
        } else {
            $xamlRoots = @(
                (Join-Path $repo "packages\MostaqlK.Maui.Shared"),
                (Join-Path $repo "apps\desktop"),
                (Join-Path $repo "apps\mobile")
            ) | Where-Object { Test-Path $_ }
            $xamlFiles = @(foreach ($r in $xamlRoots) {
                Get-ChildItem -Path $r -Recurse -Filter *.xaml -File |
                    Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
                    ForEach-Object { $_.FullName }
            })
            if ($xamlFiles.Count -eq 0) { return }
            dotnet xstyler -f ($xamlFiles -join ',') -c xamlstyler.json -p -l Minimal
        }
        if ($LASTEXITCODE -ne 0) { throw "xstyler format check failed (exit $LASTEXITCODE)" }
    } finally {
        Pop-Location
    }
}

function Invoke-DotNetTest {
    param([string]$Name, [string]$Project)

    $safeName = $Name -replace "[^A-Za-z0-9]+", "-"
    $stepResults = Join-Path $resultsDirectory $safeName
    New-Item -ItemType Directory -Path $stepResults -Force | Out-Null
    $trxName = "$safeName.trx"
    Invoke-Step $Name {
        dotnet test --project $Project --configuration Debug --results-directory $stepResults '--' --report-trx --report-trx-filename $trxName --output normal
    }
}

# --- 1. Headless suites: fast, no MAUI workload, and they carry the source lints --------------
Invoke-Step "ParserTests" {
    dotnet run --project apps/admin/tools/ParserTests -c Debug --no-launch-profile
}

Invoke-Step "CrashPathTests" {
    dotnet run --project apps/desktop/tools/CrashPathTests -c Debug --no-launch-profile
}

Invoke-Step "DbMigrationTests" {
    dotnet run --project apps/desktop/tools/DbMigrationTests -c Debug --no-launch-profile
}

Invoke-Step "ErrorHandlingAudit" {
    dotnet run --project apps/desktop/tools/ErrorHandlingAudit -- .
}

Invoke-Step "Transport ladder audit" {
    python .agents/skills/ladder/scripts/ladder_audit.py docs/architecture/transport-ladder-rules.json
}

if ($WebTests -or (Test-Path "apps/web/src/lib/pocketbase/generated.ts")) {
    Invoke-Step "Web unit tests (Vitest)" {
        # Windows PowerShell 5.1 turns native stderr lines into ErrorRecords, and
        # Invoke-Step runs with EAP=Stop — bun's benign stderr echo would throw
        # before the exit code is inspected. Continue keeps stderr in the log;
        # Invoke-Step still fails the step on a nonzero LASTEXITCODE.
        $ErrorActionPreference = "Continue"
        Push-Location apps/web
        try {
            bun run test
        } finally {
            Pop-Location
        }
    }
}

Invoke-DotNetTest "EngineTests" "apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj"

Invoke-DotNetTest "AdminTests" "apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj"

Invoke-DotNetTest "TelegramTests" "apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj"

# Coverage floor: Engine.Tests is the suite that exercises the shared 5-tier libraries
# (packages/, capabilities/, runtime/, sources/). The MTP runner uses
# Microsoft.Testing.Extensions.CodeCoverage (coverlet.collector does not apply).
# coverage.settings.xml next to the test project excludes MostaqlK.Admin and
# MostaqlK.TestSupport - transitively loaded at 0% coverage by the shared test
# infrastructure, which would dilute the signal this floor ratchets.
# Floor is deliberately below the current ~45% line rate so the gate ratchets up,
# never down; raise it as coverage grows. This measures ONLY what Engine.Tests
# touches - ParserTests/CrashPathTests/DbMigrationTests exercise their own surface.
Invoke-Step "EngineTests coverage floor" {
    $covDir = Join-Path $resultsDirectory "EngineTests-coverage"
    $covSettings = "apps/admin/tests/MostaqlK.Engine.Tests/coverage.settings.xml"
    New-Item -ItemType Directory -Path $covDir -Force | Out-Null
    dotnet test --project apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj --configuration Debug --coverage --coverage-output-format cobertura --coverage-settings $covSettings --results-directory $covDir
    if ($LASTEXITCODE -ne 0) { throw "coverage test run failed (exit $LASTEXITCODE)" }
    $cobertura = Get-ChildItem -Path $covDir -Filter *.cobertura.xml -Recurse | Select-Object -First 1
    if (-not $cobertura) { throw "no cobertura report produced under $covDir" }
    [xml]$xml = Get-Content $cobertura.FullName
    $lineRate = [double]$xml.coverage.'line-rate'
    Write-Host ("  line coverage: {0:P1} (floor 40.0%)" -f $lineRate)
    if ($lineRate -lt 0.40) { throw "line coverage $($lineRate.ToString('P1')) below 40% floor" }
}

if (-not ($Quick -or $SkipFormat)) {
    Invoke-Step "restore windows assets for format" {
        dotnet restore packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj --no-dependencies -p:TargetFrameworks=$target
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for MostaqlK.Maui.Shared (exit $LASTEXITCODE)" }
        dotnet restore apps/desktop/MostaqlK.Desktop.csproj --no-dependencies -p:TargetFrameworks=$target
    }
}

if ($Quick -or $SkipFormat) {
    Write-Host ""
    Write-Host "skipped format check (Quick/SkipFormat)" -ForegroundColor DarkGray
} else {
    # MAUI's platform folders cannot be evaluated as one target without the Android/iOS/Mac
    # workloads. Verify MostaqlK.Maui.Shared + desktop whitespace and IDE style separately;
    # the Windows build below remains the analyzer/code-style gate for the shipped target.
    # The web solution gets the same whitespace+style pair - never the `dotnet format` metaverb,
    # whose analyzer-fix pass conflicts with the warnings-only analyzer baseline (see .globalconfig).
    if ($FormatChanged) {
        $allChanged = @(
            (git diff --name-only --diff-filter=d HEAD 2>$null) +
            (git ls-files --others --exclude-standard 2>$null) |
            Select-Object -Unique
        )
        $changed = @($allChanged | Where-Object { $_ -like "*.cs" })
        $mauiSharedChanged = @($changed | Where-Object { $_ -match '^packages/MostaqlK\.Maui\.Shared/' })
        if ($mauiSharedChanged.Count -eq 0) {
            [void]$script:results.Add([pscustomobject]@{ Step = "format maui-shared (changed files)"; Passed = $true; Seconds = 0 })
        } else {
            Invoke-Step "format maui-shared whitespace ($($mauiSharedChanged.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "whitespace", "packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj", "--verify-no-changes", "--no-restore", "--include")
                $formatArgs += $mauiSharedChanged
                & dotnet @formatArgs 2>$null
            }
            Invoke-Step "format maui-shared style ($($mauiSharedChanged.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "style", "packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj", "--verify-no-changes", "--severity", "warn", "--no-restore", "--include")
                $formatArgs += $mauiSharedChanged
                & dotnet @formatArgs 2>$null
            }
        }
        $desktopChanged = @($changed | Where-Object { $_ -match '^apps/desktop/' -and $_ -notmatch '^apps/desktop/tools/' })
        if ($desktopChanged.Count -eq 0) {
            Write-Host ""
            Write-Host "=== format desktop (changed files) ===`n  no desktop .cs changes; nothing to check" -ForegroundColor Cyan
            [void]$script:results.Add([pscustomobject]@{ Step = "format desktop (changed files)"; Passed = $true; Seconds = 0 })
        } else {
            Invoke-Step "format desktop whitespace ($($desktopChanged.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "whitespace", "apps/desktop/MostaqlK.Desktop.csproj", "--verify-no-changes", "--no-restore", "--include")
                $formatArgs += $desktopChanged
                & dotnet @formatArgs 2>$null
            }
            Invoke-Step "format desktop style ($($desktopChanged.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "style", "apps/desktop/MostaqlK.Desktop.csproj", "--verify-no-changes", "--severity", "warn", "--no-restore", "--include")
                $formatArgs += $desktopChanged
                & dotnet @formatArgs 2>$null
            }
        }
        if ($changed.Count -eq 0) {
            [void]$script:results.Add([pscustomobject]@{ Step = "format web whitespace+style (changed files)"; Passed = $true; Seconds = 0 })
        } else {
            Invoke-Step "format web whitespace ($($changed.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "whitespace", "apps/admin/MostaqlK.Web.slnx", "--verify-no-changes", "--no-restore", "--include")
                $formatArgs += $changed
                & dotnet @formatArgs 2>$null
            }
            Invoke-Step "format web style ($($changed.Count) changed .cs)" {
                $ErrorActionPreference = 'Continue'
                $formatArgs = @("format", "style", "apps/admin/MostaqlK.Web.slnx", "--verify-no-changes", "--severity", "warn", "--no-restore", "--include")
                $formatArgs += $changed
                & dotnet @formatArgs 2>$null
            }
        }
        $xamlChanged = @($allChanged | Where-Object { $_ -match '^(packages/MostaqlK\.Maui\.Shared|apps/desktop|apps/mobile)/.*\.xaml$' })
        if ($xamlChanged.Count -eq 0) {
            [void]$script:results.Add([pscustomobject]@{ Step = "format xaml (changed files)"; Passed = $true; Seconds = 0 })
        } else {
            Invoke-Step "format xaml ($($xamlChanged.Count) changed .xaml)" {
                Invoke-XamlStylerVerify -Files $xamlChanged
            }
        }
    } else {
        Invoke-Step "format maui-shared whitespace (verify)" {
            $ErrorActionPreference = 'Continue'
            dotnet format whitespace packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj --verify-no-changes --no-restore 2>$null
        }
        Invoke-Step "format maui-shared style (severity warn)" {
            $ErrorActionPreference = 'Continue'
            dotnet format style packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj --verify-no-changes --severity warn --no-restore 2>$null
        }
        Invoke-Step "format desktop whitespace (verify)" {
            $ErrorActionPreference = 'Continue'
            dotnet format whitespace apps/desktop/MostaqlK.Desktop.csproj --verify-no-changes --no-restore 2>$null
        }
        Invoke-Step "format desktop style (severity warn)" {
            $ErrorActionPreference = 'Continue'
            dotnet format style apps/desktop/MostaqlK.Desktop.csproj --verify-no-changes --severity warn --no-restore 2>$null
        }
        # whitespace + style only, same as the desktop steps: the bare `dotnet format`
        # metaverb also verifies ANALYZER fixes, and the repo-wide third-party analyzer
        # stack (Directory.Build.props) reports thousands of warn-level findings that
        # must not fail this gate while the warning baseline is being ratcheted.
        Invoke-Step "format web whitespace (verify)" {
            $ErrorActionPreference = 'Continue'
            dotnet format whitespace apps/admin/MostaqlK.Web.slnx --verify-no-changes --no-restore 2>$null
        }
        Invoke-Step "format web style (severity warn)" {
            $ErrorActionPreference = 'Continue'
            dotnet format style apps/admin/MostaqlK.Web.slnx --verify-no-changes --severity warn --no-restore 2>$null
        }
        Invoke-Step "format xaml (xstyler verify)" {
            Invoke-XamlStylerVerify
        }
    }
}

if ($Build) {
    # --- 3. Builds: EnforceCodeStyleInBuild is on in the csproj, so a build IS a style gate ----
    Invoke-Step "restore windows assets (no dependencies)" {
        dotnet restore packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj --no-dependencies -p:TargetFrameworks=$target
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for MostaqlK.Maui.Shared (exit $LASTEXITCODE)" }
        dotnet restore apps/desktop/MostaqlK.Desktop.csproj --no-dependencies -p:TargetFrameworks=$target
    }
    Invoke-Step "restore tier assets" {
        foreach ($proj in @(
            "packages/MostaqlK.Types/MostaqlK.Types.csproj",
            "packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj",
            "capabilities/MostaqlK.Capabilities/MostaqlK.Capabilities.csproj",
            "runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj",
            "sources/MostaqlK.Sources.Mostaql/MostaqlK.Sources.Mostaql.csproj",
            "sources/MostaqlK.Sources.Nafezly/MostaqlK.Sources.Nafezly.csproj",
            "sources/MostaqlK.Sources.Upwork/MostaqlK.Sources.Upwork.csproj",
            "sources/MostaqlK.Sources.Elharefa/MostaqlK.Sources.Elharefa.csproj"
        )) {
            dotnet restore $proj
            if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for $proj (exit $LASTEXITCODE)" }
        }
    }
    $buildFrameworkArgs = @("-p:TargetFrameworks=$target", "--no-restore")
    Invoke-Step "build windows canary" {
        dotnet build apps/desktop/MostaqlK.Desktop.csproj -f $target -c Debug -p:Channel=canary @buildFrameworkArgs --nologo -v q
    }
    Invoke-Step "build windows stable" {
        dotnet build apps/desktop/MostaqlK.Desktop.csproj -f $target -c Debug -p:Channel=stable @buildFrameworkArgs --nologo -v q
    }
}

if ($Android) {
    Invoke-Step "build android" {
        # No -p:TargetFrameworks=: the global leaks into the shared tier libraries'
        # implicit restore and breaks them (NETSDK1005); -f alone is sufficient here.
        $androidArgs = @("build", "apps/mobile/MostaqlK.Mobile.csproj", "-f", "net11.0-android", "-c", "Debug", "--nologo", "-v", "q")
        if (-not [string]::IsNullOrWhiteSpace($JavaSdkDirectory)) { $androidArgs += "-p:JavaSdkDirectory=$JavaSdkDirectory" }
        dotnet @androidArgs
    }
}

if ($AdminE2E) {
    Invoke-Step "Admin browser E2E" {
        $e2eArguments = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "apps/admin/tools/admin-e2e.ps1")
        if ($AdminE2EProductionLike) {
            $e2eArguments += "-ProductionLike"
        }
        powershell @e2eArguments
    }
}

if ($Smoke) {
    # Publishes both channels: minutes, not seconds. Use -SkipPublish afterwards for re-runs.
    Invoke-Step "coexistence smoke (${SoakSeconds}s soak)" {
        powershell -NoProfile -ExecutionPolicy Bypass -File apps/desktop/tools/coexistence-smoke.ps1 -SoakSeconds $SoakSeconds
    }
}

# --- Verdict ---------------------------------------------------------------------------------
Write-Host ""
Write-Host ("=" * 62)
$failed = @($script:results | Where-Object { -not $_.Passed })
foreach ($r in $script:results) {
    $mark = if ($r.Passed) { "PASS" } else { "FAIL" }
    Write-Host ("  {0,-32} {1,4}  {2}s" -f $r.Step, $mark, $r.Seconds)
}
Write-Host ("=" * 62)
$summaryPath = Join-Path $resultsDirectory "summary.json"
$summaryJson = [pscustomobject]@{
    generatedAtUtc = [DateTimeOffset]::UtcNow.ToString("o")
    repository = $repo
    passed = ($failed.Count -eq 0)
    results = @($script:results)
} | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText($summaryPath, $summaryJson, [System.Text.UTF8Encoding]::new($false))
if ($failed.Count -gt 0) {
    Write-Host "QUALITY GATE FAILED: $($failed.Count) of $($script:results.Count) steps" -ForegroundColor Red
    Write-Host "Quality summary: $summaryPath" -ForegroundColor Red
    exit 1
}
Write-Host "QUALITY GATE PASSED ($($script:results.Count) steps)" -ForegroundColor Green
Write-Host "Quality summary: $summaryPath" -ForegroundColor Green
exit 0
