param(
    [Parameter(Position = 0)]
    [ValidateSet("web", "db", "desktop", "maui", "admin", "gate", "help")]
    [string]$Target = "help",

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
Set-Location $repo

switch ($Target) {
    "web" {
        Write-Host "Starting Astro Web (apps/web)..." -ForegroundColor Cyan
        & bun run --cwd (Join-Path $repo "apps\web") dev @ExtraArgs
    }
    "db" {
        Write-Host "Starting PocketBase (apps/web/pocketbase)..." -ForegroundColor Cyan
        & bun run --cwd (Join-Path $repo "apps\web") db:serve @ExtraArgs
    }
    { $_ -in @("desktop", "maui") } {
        Write-Host "Starting MAUI Desktop (apps/desktop)..." -ForegroundColor Cyan
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo "apps\desktop\scripts\run.ps1") @ExtraArgs
    }
    "admin" {
        Write-Host "Starting Blazor Admin (apps/admin)..." -ForegroundColor Cyan
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo "apps\admin\scripts\run-admin.ps1") @ExtraArgs
    }
    "gate" {
        Write-Host "Running Quick Quality Gate..." -ForegroundColor Cyan
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo "tools\quality-gate.ps1") -Quick @ExtraArgs
    }
    default {
        Write-Host "MostaqlK Universal Launcher" -ForegroundColor Cyan
        Write-Host "Usage: .\start.ps1 <target> [args]"
        Write-Host "  web      Start Astro web dev server (apps/web)"
        Write-Host "  db       Start PocketBase server (apps/web/pocketbase)"
        Write-Host "  desktop  Start MAUI desktop app (apps/desktop)"
        Write-Host "  admin    Start Blazor Admin app (apps/admin)"
        Write-Host "  gate     Run quick .NET quality gate (tools/quality-gate.ps1 -Quick)"
    }
}
