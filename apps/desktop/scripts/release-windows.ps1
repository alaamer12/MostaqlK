param (
    [Parameter(Mandatory=$false)]
    # "Portable" (PublishSingleFile) is deprecated: the apphost extracts native assets to
    # %TEMP%\.net\<app>\<hash>\ before managed code runs, and temp maintenance evicts that
    # tree -> hours-in 0xC0000005 in Microsoft.UI.Xaml.dll. See
    # docs/postmortems/windows-single-file-temp-eviction-and-native-crash-handling.md.
    [ValidateSet("Directory")]
    [string]$Type = "Directory",

    [Parameter(Mandatory=$false)]
    [ValidateSet("x64", "arm64", "x86")]
    [string]$Arch = "x64",

    [Parameter(Mandatory=$false)]
    [switch]$ResetDatabase,

    [Parameter(Mandatory=$false)]
    [ValidateSet("stable", "canary")]
    [string]$Channel = "stable"
)

$target = "net11.0-windows10.0.19041.0"
$projectName = "MostaqlK"
$rid = "win-$Arch"
# Absolute path anchored at the project dir: `dotnet publish` resolves its default
# output relative to the .csproj, NOT the caller's CWD — a relative $outputBase here
# silently reorganized a stale repo-root\bin copy instead of the fresh publish.
$outputBase = Join-Path $PSScriptRoot "..\bin\Release\$target\$rid\publish"
$exePath = "$outputBase\$projectName.exe"

Write-Host "Releasing MostaqlK for Windows ($Type mode, Arch: $Arch, RID: $rid, channel: $Channel)..." -ForegroundColor Cyan

# Stop any running MostaqlK processes to avoid file locks on the database and output executable
$runningProcesses = Get-Process -Name $projectName -ErrorAction SilentlyContinue
if ($runningProcesses) {
    Write-Host "Stopping running $projectName process(es)..." -ForegroundColor Yellow
    $runningProcesses | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}

# Reset state for clean release startup (skips database reset by default unless -ResetDatabase is specified).
# The reset scripts target the STABLE data root (%LocalAppData%\MostaqlK), so a canary release must never run them.
$toolsDir = Join-Path $PSScriptRoot "..\tools"
if ($Channel -eq "stable" -and (Test-Path $toolsDir)) {
    Write-Host "Running reset scripts for clean startup state..." -ForegroundColor Cyan
    $resetScripts = Get-ChildItem -Path $toolsDir -File | Where-Object { 
        ($_.Name -like "reset*.ps1" -or $_.Name -like "reset_*.ps1" -or $_.Name -like "reset-*.ps1") -and
        ($ResetDatabase -or $_.Name -notlike "*database*")
    }
    foreach ($script in $resetScripts) {
        try {
            Write-Host "  Invoking $($script.Name)..." -ForegroundColor Gray
            $cmd = Get-Command $script.FullName -ErrorAction SilentlyContinue
            if ($cmd -and $cmd.Parameters.ContainsKey('ConfirmReset')) {
                & $script.FullName -ConfirmReset -ErrorAction Stop
            } else {
                & $script.FullName -ErrorAction Stop
            }
        } catch {
            Write-Host "  $($script.Name) skipped or completed with message: $($_.Exception.Message)" -ForegroundColor DarkGray
        }
    }
    if (-not $ResetDatabase) {
        Write-Host "  Preserving local database (use -ResetDatabase to wipe database)." -ForegroundColor DarkGray
    }
} elseif ($Channel -eq "canary") {
    Write-Host "Skipping reset scripts for the canary channel (they target the stable data root)." -ForegroundColor DarkGray
}

# Restore must run per-project, mirroring tools/quality-gate.ps1: a single
# `dotnet publish -p:TargetFrameworks=<windows TFM>` leaks that global property into the
# shared tier libraries' restore (NU1102 Mono packs / NETSDK1005 missing targets), while
# omitting it makes graph restore apply the win-x64 RID to every TFM (NU1102 again).
$repoRoot = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent
$csprojPath = Join-Path $PSScriptRoot "..\MostaqlK.Desktop.csproj"
$mauiSharedCsproj = Join-Path $repoRoot "packages\MostaqlK.Maui.Shared\MostaqlK.Maui.Shared.csproj"
$tierProjects = @(
    "packages\MostaqlK.Types\MostaqlK.Types.csproj",
    "packages\MostaqlK.Foundation\MostaqlK.Foundation.csproj",
    "capabilities\MostaqlK.Capabilities\MostaqlK.Capabilities.csproj",
    "runtime\MostaqlK.Runtime\MostaqlK.Runtime.csproj",
    "sources\MostaqlK.Sources.Mostaql\MostaqlK.Sources.Mostaql.csproj",
    "sources\MostaqlK.Sources.Nafezly\MostaqlK.Sources.Nafezly.csproj"
) | ForEach-Object { Join-Path $repoRoot $_ }

Write-Host "Restoring Windows publish assets (per-project)..." -ForegroundColor Cyan
dotnet restore $mauiSharedCsproj --no-dependencies -p:TargetFrameworks=$target
if ($LASTEXITCODE -ne 0) { Write-Error "dotnet restore failed for MostaqlK.Maui.Shared (exit $LASTEXITCODE)"; exit $LASTEXITCODE }
dotnet restore $csprojPath --no-dependencies -r $rid -p:TargetFrameworks=$target -p:PublishReadyToRun=true
if ($LASTEXITCODE -ne 0) { Write-Error "dotnet restore failed for $csprojPath (exit $LASTEXITCODE)"; exit $LASTEXITCODE }
# Referenced projects strip RID/R2R/single-file globals via GlobalPropertiesToRemove in
# MostaqlK.Desktop.csproj, so the tier libraries restore plainly (NETSDK1005/1047/1094).
foreach ($proj in $tierProjects) {
    dotnet restore $proj
    if ($LASTEXITCODE -ne 0) { Write-Error "dotnet restore failed for $proj (exit $LASTEXITCODE)"; exit $LASTEXITCODE }
}

Write-Host "Configuring for normal directory export..." -ForegroundColor Cyan
$publishArgs = @(
    "publish", $csprojPath,
    "-f", $target,
    "-c", "Release",
    "-r", $rid,
    "-o", $outputBase,
    "--no-restore",
    "-p:TargetFrameworks=$target",
    "-p:Channel=$Channel",
    "-p:PublishReadyToRun=true",
    "-p:PublishSingleFile=false",
    "-p:SelfContained=true",
    "-p:SatelliteResourceLanguages=ar"
)

dotnet @publishArgs

if ($LASTEXITCODE -eq 0) {
    # WinUI's Microsoft.ui.xaml.dll loads its own strings from <its own folder>\<lang>\
    # Microsoft.ui.xaml.dll.mui and hard-fails ~4s into the first layout pass (WinUI.
    # UnhandledException 0x80004002 -> XAML fail-fast 0xc000027b) when the en-US fallback is missing.
    # A layout without it is not runnable, so that must be a build error here, not a crash on the
    # user's machine. The locale MUI folders sit loose next to the exe in the directory layout
    # (verified: deleting them via a locale-prune target killed every published build ~4s after
    # launch while `dotnet build` outputs survived).
    $muiName = "Microsoft.ui.xaml.dll.mui"
    $winUiMui = Join-Path $outputBase "en-US\$muiName"
    if (-not (Test-Path $winUiMui)) {
        Write-Host "Release failed: publish layout is missing the WinUI MUI fallback: $winUiMui" -ForegroundColor Red
        exit 1
    }

    # Portable-layout shim: the flat publish tree cannot be reorganized into subfolders
    # (apphost/WinRT/.mui all resolve relative to the exe dir), so the release ships
    # MostaqlK.exe (tiny launcher) at the root + the full payload under app\.
    # See apps/desktop/launcher/ and docs/steering/tech/desktop/desktop-runtime.md §1.
    Write-Host "Applying launcher layout (MostaqlK.exe + app\ payload)..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "..\launcher\build-launcher.ps1")
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Launcher build failed with exit code $LASTEXITCODE."
        exit $LASTEXITCODE
    }

    $appDir = Join-Path $outputBase "app"
    # Both channels share this publish dir: a previous run already moved its payload into
    # app\, so Move-Item below would collide on every existing directory. Drop the stale
    # payload first — the publish output at the top level is the fresh source of truth.
    if (Test-Path $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
    New-Item -ItemType Directory -Path $appDir -Force | Out-Null
    Get-ChildItem -Path $outputBase -Force | Where-Object { $_.Name -ne "app" } |
        Move-Item -Destination $appDir -Force
    Copy-Item -Path (Join-Path $PSScriptRoot "..\launcher\bin\MostaqlK.exe") -Destination $exePath -Force

    Write-Host "Release successful!" -ForegroundColor Green
    Write-Host "Output located at: $outputBase" -ForegroundColor Gray
    if (Test-Path $exePath) {
        $fileInfo = Get-Item $exePath
        $sizeMB = [math]::Round($fileInfo.Length / 1MB, 2)
        Write-Host "Executable generated: $($fileInfo.FullName) ($sizeMB MB)" -ForegroundColor Green
    } else {
        Write-Warning "Executable not found at expected path: $exePath"
    }
} else {
    Write-Host "Release failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}
