param(
    [int]$Port = 5099,
    [string]$DataRoot = "",
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$adminRoot = Split-Path $PSScriptRoot -Parent

$envFile = Join-Path $adminRoot ".env"
if (Test-Path $envFile) {
    foreach ($rawLine in (Get-Content $envFile)) {
        $line = $rawLine.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith("#")) { continue }
        $idx = $line.IndexOf("=")
        if ($idx -le 0) { continue }
        $key = $line.Substring(0, $idx).Trim()
        $val = $line.Substring($idx + 1).Trim().Trim('"').Trim("'")
        if ($key -and [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($key))) {
            [Environment]::SetEnvironmentVariable($key, $val)
        }
    }
}

if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $DataRoot = $env:Admin__DataRoot
}
if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $DataRoot = $env:ADMIN_DATA_ROOT
}
if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $DataRoot = Join-Path $adminRoot ".data"
}
if (-not [System.IO.Path]::IsPathRooted($DataRoot)) {
    $DataRoot = Join-Path $adminRoot $DataRoot
}
$DataRoot = [System.IO.Path]::GetFullPath($DataRoot)

if ([string]::IsNullOrWhiteSpace($env:ADMIN_EMAIL) -or
    [string]::IsNullOrWhiteSpace($env:ADMIN_PASSWORD)) {
    throw "Set ADMIN_EMAIL and ADMIN_PASSWORD (e.g. in apps/admin/.env) before starting the Admin."
}

$env:Admin__DataRoot = $DataRoot
$env:PORT = $Port.ToString()
$env:ASPNETCORE_ENVIRONMENT = "Development"
New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null

$arguments = @("run", "--project", (Join-Path $adminRoot "src\MostaqlK.Admin\MostaqlK.Admin.csproj"), "--no-launch-profile")
if ($NoBuild) { $arguments += "--no-build" }
& dotnet @arguments
