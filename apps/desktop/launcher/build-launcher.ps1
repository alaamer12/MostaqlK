# Builds the portable-layout launcher shim (MostaqlK.exe -> app\MostaqlK.exe).
# Requires Visual Studio C++ tools (located via vswhere). Output: launcher\bin\MostaqlK.exe
# (bin/ is git-ignored; the binary is produced at release time, never committed.)
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$launcherDir = $PSScriptRoot
$repoRoot = Split-Path (Split-Path $launcherDir -Parent) -Parent
$outDir = Join-Path $launcherDir "bin"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    $vswhere = "${env:ProgramFiles}\Microsoft Visual Studio\Installer\vswhere.exe"
}
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) {
    Write-Error "Visual Studio C++ tools not found (vswhere returned no installation)."
    exit 1
}

$vcvars = Join-Path $vsPath "VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $vcvars)) {
    Write-Error "vcvars64.bat not found at $vcvars"
    exit 1
}

$opt = if ($Configuration -eq "Debug") { "/Od /Zi" } else { "/O2 /MT" }
$cmd = "`"$vcvars`" >nul 2>&1 && rc /nologo /fo `"$outDir\app.res`" `"$launcherDir\app.rc`" && cl $opt /nologo /W3 /EHsc /std:c++17 `"$launcherDir\launcher.cpp`" `"$outDir\app.res`" /Fe`"$outDir\MostaqlK.exe`" /Fo`"$outDir\\`" /link /SUBSYSTEM:WINDOWS user32.lib"

Write-Host "Building launcher: $cmd" -ForegroundColor Cyan
cmd /c $cmd
if ($LASTEXITCODE -ne 0) {
    Write-Error "Launcher build failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

# Tidy intermediate objects next to the exe.
Get-ChildItem -Path $outDir -Filter *.obj -File | Remove-Item -Force -ErrorAction SilentlyContinue

$exe = Join-Path $outDir "MostaqlK.exe"
Write-Host "Launcher built: $exe ($([Math]::Round((Get-Item $exe).Length / 1KB, 1)) KB)" -ForegroundColor Green
