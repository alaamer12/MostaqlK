param(
    [int]$Port = 5099,
    [string]$DataRoot = "",
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$repo = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent
if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $DataRoot = Join-Path $repo ".repertoire\progress\admin-runtime"
}
$DataRoot = [System.IO.Path]::GetFullPath($DataRoot)

if ([string]::IsNullOrWhiteSpace($env:ADMIN_EMAIL) -or
    [string]::IsNullOrWhiteSpace($env:ADMIN_PASSWORD)) {
    throw "Set ADMIN_EMAIL and ADMIN_PASSWORD before starting the Admin."
}

$env:Admin__DataRoot = $DataRoot
$env:PORT = $Port.ToString()
$env:ASPNETCORE_ENVIRONMENT = "Development"
New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null

$arguments = @("run", "--project", (Join-Path $repo "apps\admin\src\MostaqlK.Admin\MostaqlK.Admin.csproj"), "--no-launch-profile")
if ($NoBuild) { $arguments += "--no-build" }
& dotnet @arguments
