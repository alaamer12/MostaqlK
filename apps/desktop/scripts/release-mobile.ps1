param (
    [Parameter(Mandatory=$false)]
    [ValidateSet("Android", "iOS", "Both")]
    [string]$Platform = "Both",

    [Parameter(Mandatory=$false)]
    [ValidateSet("stable", "canary")]
    [string]$Channel = "stable",

    [Parameter(Mandatory=$false)]
    [switch]$ResetDatabase
)

$ErrorActionPreference = "Stop"
$csprojPath = Join-Path $PSScriptRoot "..\..\mobile\MostaqlK.Mobile.csproj"

[xml]$csproj = Get-Content $csprojPath
$mobileGroup = $csproj.Project.PropertyGroup | Where-Object { $_.Label -eq "MobileVersion" } | Select-Object -First 1
if (-not $mobileGroup) {
    Write-Error "Missing Label='MobileVersion' PropertyGroup in $csprojPath"
    exit 1
}

$displayVersion = $mobileGroup.ApplicationDisplayVersion
$appVersion = $mobileGroup.ApplicationVersion
$baseVersion = $mobileGroup.Version

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " Releasing MostaqlK Mobile ($Platform)" -ForegroundColor Cyan
Write-Host " Channel:       $Channel" -ForegroundColor Yellow
Write-Host " Version:       $displayVersion (Build $appVersion, Base $baseVersion)" -ForegroundColor Yellow
Write-Host "==========================================" -ForegroundColor Cyan

# Reset state for clean release startup (skips database reset by default unless -ResetDatabase is specified)
$toolsDir = Join-Path $PSScriptRoot "..\tools"
if (Test-Path $toolsDir) {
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
}

if ($Platform -eq "Android" -or $Platform -eq "Both") {
    Write-Host "Publishing for Android ($Channel)..." -ForegroundColor Cyan
    # No -p:TargetFrameworks= and no -r: the RID-less publish restores the full graph
    # cleanly; the override leaks into shared tier restores (NETSDK1005).
    dotnet publish $csprojPath -f net11.0-android -c Release -p:Channel=$Channel
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Android Release failed!" -ForegroundColor Red
        if ($Platform -ne "Both") { exit $LASTEXITCODE }
    }
}

if ($Platform -eq "iOS" -or $Platform -eq "Both") {
    Write-Host "Publishing for iOS ($Channel)..." -ForegroundColor Cyan
    # Note: iOS publish requires a Mac or a connected Mac for signing
    dotnet publish $csprojPath -f net11.0-ios -c Release -p:Channel=$Channel
    if ($LASTEXITCODE -ne 0) {
        Write-Host "iOS Release failed!" -ForegroundColor Red
        if ($Platform -ne "Both") { exit $LASTEXITCODE }
    }
}

Write-Host "Mobile release process completed." -ForegroundColor Green
