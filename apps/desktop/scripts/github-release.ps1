param(
    [string]$Arch = "x64",
    [switch]$Force,
    [switch]$CheckOnly,
    [switch]$ResetDatabase,
    [ValidateSet("stable", "canary")]
    [string]$Channel = "stable"
)

$ErrorActionPreference = "Stop"

$scriptDir = $PSScriptRoot
$repoRoot = Split-Path (Split-Path (Split-Path $scriptDir -Parent) -Parent) -Parent
$csprojPath = Join-Path $repoRoot "apps\desktop\MostaqlK.Desktop.csproj"

if (-not (Test-Path $csprojPath)) {
    Write-Error "Could not find apps/desktop/MostaqlK.Desktop.csproj at $csprojPath"
    exit 1
}

# 1. Extract DesktopVersion from apps/desktop/MostaqlK.Desktop.csproj
[xml]$csproj = Get-Content $csprojPath
$desktopGroup = $csproj.Project.PropertyGroup | Where-Object { $_.Label -eq "DesktopVersion" } | Select-Object -First 1
if (-not $desktopGroup) {
    $desktopGroup = $csproj.Project.PropertyGroup | Where-Object { $_.ApplicationDisplayVersion } | Select-Object -First 1
}
$displayVersion = $desktopGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
$appVersion = $desktopGroup.ApplicationVersion | Where-Object { $_ } | Select-Object -First 1
$baseVersion = $desktopGroup.Version | Where-Object { $_ } | Select-Object -First 1

if (-not $displayVersion) {
    $displayVersion = "1.0.0"
}
if (-not $appVersion) {
    $appVersion = "1"
}
if (-not $baseVersion) {
    $baseVersion = $displayVersion
}

# Stable releases use clean SemVer (v1.0.4); the dev counter and the -canary suffix belong to the
# canary channel (v1.0.4.dev43-canary), which is published as a GitHub prerelease.
if ($Channel -eq "canary") {
    $tag = "v$displayVersion-canary"
} else {
    $tag = "v$baseVersion"
}
$isPrerelease = ($Channel -eq "canary").ToString().ToLowerInvariant()
$releaseTitle = "MostaqlK $tag"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " MostaqlK Release Automation" -ForegroundColor Cyan
Write-Host " Channel:       $Channel" -ForegroundColor Yellow
Write-Host " Version:       $displayVersion (Build $appVersion)" -ForegroundColor Yellow
Write-Host " Target Tag:    $tag" -ForegroundColor Yellow
Write-Host " Prerelease:    $isPrerelease" -ForegroundColor Yellow
Write-Host " Architecture:  $Arch" -ForegroundColor Yellow
Write-Host "==========================================" -ForegroundColor Cyan

# 2. Check If Tag/Release Already Exists on GitHub
$shouldRelease = $true
$ghCli = Get-Command "gh" -ErrorAction SilentlyContinue

if ($ghCli -and (-not $Force)) {
    try {
        $null = & gh release view $tag 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Host "GitHub release $tag already exists. Skipping publish." -ForegroundColor Yellow
            $shouldRelease = $false
        } else {
            Write-Host "GitHub release $tag does not exist yet. Proceeding with release." -ForegroundColor Green
            $shouldRelease = $true
        }
    } catch {
        Write-Host "Could not query GitHub releases ($($_.Exception.Message)). Assuming new release." -ForegroundColor Gray
        $shouldRelease = $true
    }
} elseif ($Force) {
    Write-Host "Force switch specified. Proceeding with release regardless of existing tags." -ForegroundColor Magenta
    $shouldRelease = $true
}

# Export outputs for GitHub Actions if running inside CI
if ($env:GITHUB_OUTPUT) {
    "version=$displayVersion" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "app_version=$appVersion" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "tag=$tag" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "release_title=$releaseTitle" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "is_prerelease=$isPrerelease" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "should_release=$($shouldRelease.ToString().ToLower())" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
}

if ($CheckOnly) {
    Write-Host "CheckOnly switch provided. Exiting early." -ForegroundColor Cyan
    exit 0
}

if (-not $shouldRelease) {
    Write-Host "No release needed. Done." -ForegroundColor Green
    exit 0
}

# 3. Build Windows Directory Publish (single-file "Portable" is deprecated — see release-windows.ps1)
$releaseScript = Join-Path $scriptDir "release-windows.ps1"
$releaseScriptArgs = @{ Type = "Directory"; Arch = $Arch; Channel = $Channel }
if ($ResetDatabase) {
    $releaseScriptArgs.ResetDatabase = $true
}
Write-Host "Running release script: $releaseScript $($releaseScriptArgs -join ' ')" -ForegroundColor Cyan
& $releaseScript @releaseScriptArgs

if ($LASTEXITCODE -ne 0) {
    Write-Error "Release build failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

# 4. Locate and Verify Publish Layout
$target = "net11.0-windows10.0.19041.0"
$rid = "win-$Arch"
$publishDir = Join-Path $repoRoot "apps\desktop\bin\Release\$target\$rid\publish"
$sourceExe = Join-Path $publishDir "MostaqlK.exe"

if (-not (Test-Path $sourceExe)) {
    Write-Error "Expected executable was not found at $sourceExe"
    exit 1
}

$fileCount = (Get-ChildItem -Path $publishDir -Recurse -File).Count
Write-Host "Found publish layout: $publishDir ($fileCount files)" -ForegroundColor Green

# 5. Stage Release Artifacts
$stageDir = Join-Path $repoRoot "release_artifacts"
if (Test-Path $stageDir) {
    Remove-Item -Path $stageDir -Recurse -Force
}
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

$stagedZipName = "MostaqlK-$tag-windows-$Arch.zip"
$destZip = Join-Path $stageDir $stagedZipName

# Zip the whole publish folder under a MostaqlK/ top-level directory so users extract
# to a single named folder. Payload is staged outside release_artifacts so the artifact
# upload does not ship a second 250 MB+ copy of the tree.
$payloadStage = Join-Path ([System.IO.Path]::GetTempPath()) "mostaqlk-release-payload"
if (Test-Path $payloadStage) {
    Remove-Item -Path $payloadStage -Recurse -Force
}
$payloadDir = Join-Path $payloadStage "MostaqlK"
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null

Write-Host "Copying publish layout to $payloadDir..." -ForegroundColor Gray
Copy-Item -Path (Join-Path $publishDir "*") -Destination $payloadDir -Recurse -Force

Write-Host "Compressing publish layout into $destZip..." -ForegroundColor Gray
if (Test-Path $destZip) {
    Remove-Item -Path $destZip -Force
}
Compress-Archive -Path $payloadDir -DestinationPath $destZip -Force
Remove-Item -Path $payloadStage -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "==========================================" -ForegroundColor Green
Write-Host " Release Artifacts Ready:" -ForegroundColor Green
Get-ChildItem -Path $stageDir | ForEach-Object {
    Write-Host "  - $($_.Name) ($([Math]::Round($_.Length / 1MB, 2)) MB)" -ForegroundColor Gray
}
Write-Host "==========================================" -ForegroundColor Green

if ($env:GITHUB_OUTPUT) {
    "artifact_zip=$destZip" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "artifact_dir=$stageDir" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
}
