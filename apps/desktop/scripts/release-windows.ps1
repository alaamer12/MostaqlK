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

$target = "net10.0-windows10.0.19041.0"
$projectName = "MostaqlK"
$rid = "win-$Arch"
$outputBase = "bin\Release\$target\$rid\publish"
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

$publishArgs = @(
    "publish", "MostaqlK.Desktop.csproj",
    "-f", $target,
    "-c", "Release",
    "-r", $rid,
    "-p:TargetFrameworks=$target",
    "-p:Channel=$Channel",
    "-p:PublishReadyToRun=true",
    "-p:SatelliteResourceLanguages=ar"
)

Write-Host "Configuring for normal directory export..." -ForegroundColor Cyan
$publishArgs += "-p:PublishSingleFile=false"
$publishArgs += "-p:SelfContained=true"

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
