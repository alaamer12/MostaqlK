<#
.SYNOPSIS
  End-to-end Telegram bot lane: real admin ingestion (live mostaql/nafezly) +
  local Bot API emulator + real MostaqlK.Telegram host + live-lane xunit driver.

.DESCRIPTION
  Starts three processes against isolated temp data roots:
    1. apps/admin        - Platform API v1 + Hangfire ingestion (live scraping)
    2. TelegramBotApiEmulator - zero-auth Bot API stand-in with /__control/*
    3. apps/telegram     - real bot host pointed at the emulator via
                           MOSTAQLK_TG_BOT_API_URL
  Then runs MostaqlK.E2E TelegramBotLiveTests, which drives /start -> source ->
  category -> confirm and asserts the live-ingested project alert arrives.

  Prerequisites: dotnet SDK 11, repo built (script builds the three projects).
  Live lane: requires outbound network to mostaql.com / nafezly.com.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/e2e-telegram.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/e2e-telegram.ps1 -KeepData
#>
[CmdletBinding()]
param(
    [int]$AdminPort = 5099,
    [int]$EmulatorPort = 5091,
    [string]$RunId = (Get-Date -Format "yyyyMMdd-HHmmss"),
    [switch]$KeepData
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$workRoot = Join-Path $env:TEMP "mostaqlk-tg-e2e-$RunId"
$adminData = Join-Path $workRoot "admin-data"
$tgData = Join-Path $workRoot "tg-data"
$logDir = Join-Path $workRoot "logs"
New-Item -ItemType Directory -Force -Path $adminData, $tgData, $logDir | Out-Null

$envVarsToRestore = @{}
function Set-E2eEnv([string]$Name, [string]$Value) {
    if (-not $envVarsToRestore.ContainsKey($Name)) { $envVarsToRestore[$Name] = [Environment]::GetEnvironmentVariable($Name, "Process") }
    [Environment]::SetEnvironmentVariable($Name, $Value, "Process")
}
function Restore-E2eEnv {
    foreach ($kv in $envVarsToRestore.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($kv.Key, $kv.Value, "Process")
    }
}

$processes = @()
$exitCode = 1
try {
    # ---------- build ----------
    Write-Host "==> Building admin, telegram bot, emulator, E2E tests" -ForegroundColor Cyan
    dotnet build (Join-Path $repoRoot "apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj") -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "admin build failed" }
    dotnet build (Join-Path $repoRoot "apps/telegram/MostaqlK.Telegram.csproj") -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "telegram build failed" }
    dotnet build (Join-Path $repoRoot "apps/telegram/tools/TelegramBotApiEmulator/TelegramBotApiEmulator.csproj") -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "emulator build failed" }
    dotnet build (Join-Path $repoRoot "apps/admin/tests/MostaqlK.E2E/MostaqlK.E2E.csproj") -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "e2e test build failed" }

    # ---------- 1. admin ----------
    Write-Host "==> Starting admin on http://127.0.0.1:$AdminPort (data: $adminData)" -ForegroundColor Cyan
    Set-E2eEnv "PORT" "$AdminPort"
    Set-E2eEnv "Admin__DataRoot" $adminData
    Set-E2eEnv "MOSTAQLK_ENV" "dev"
    Set-E2eEnv "ASPNETCORE_ENVIRONMENT" "Development"
    $adminDll = Join-Path $repoRoot "apps/admin/src/MostaqlK.Admin/bin/Debug/net11.0/MostaqlK.Admin.dll"
    $admin = Start-Process dotnet -ArgumentList "`"$adminDll`"" -WorkingDirectory (Join-Path $repoRoot "apps/admin") `
        -RedirectStandardOutput (Join-Path $logDir "admin.out.log") -RedirectStandardError (Join-Path $logDir "admin.err.log") `
        -PassThru -NoNewWindow
    $processes += $admin

    $deadline = (Get-Date).AddMinutes(3)
    do {
        Start-Sleep -Seconds 3
        try { Invoke-RestMethod "http://127.0.0.1:$AdminPort/health/live" -TimeoutSec 5 | Out-Null; break }
        catch { if ((Get-Date) -gt $deadline) { throw "admin did not become healthy; see $logDir\admin.err.log" } }
    } while ($true)
    Write-Host "    admin healthy" -ForegroundColor Green

    # ---------- provision Platform API consumer ----------
    Write-Host "==> Provisioning Platform API consumer" -ForegroundColor Cyan
    $provOut = & dotnet $adminDll --api-provision tg-e2e "Telegram E2E" "projects:read,sources:read,queries:write" 2>&1 | Out-String
    $apiKey = [regex]::Match($provOut, "mk_\S+").Value
    if ([string]::IsNullOrWhiteSpace($apiKey)) { throw "provisioning did not emit an mk_ key:`n$provOut" }
    Write-Host "    consumer tg-e2e provisioned" -ForegroundColor Green

    # ---------- 2. emulator ----------
    Write-Host "==> Starting Bot API emulator on http://127.0.0.1:$EmulatorPort" -ForegroundColor Cyan
    $emuDll = Join-Path $repoRoot "apps/telegram/tools/TelegramBotApiEmulator/bin/Debug/net11.0/TelegramBotApiEmulator.dll"
    $emu = Start-Process dotnet -ArgumentList "`"$emuDll`"", "--urls", "http://127.0.0.1:$EmulatorPort" `
        -WorkingDirectory (Join-Path $repoRoot "apps/telegram") `
        -RedirectStandardOutput (Join-Path $logDir "emulator.out.log") -RedirectStandardError (Join-Path $logDir "emulator.err.log") `
        -PassThru -NoNewWindow
    $processes += $emu
    $deadline = (Get-Date).AddSeconds(60)
    do {
        Start-Sleep -Seconds 2
        try { Invoke-RestMethod "http://127.0.0.1:$EmulatorPort/__control/health" -TimeoutSec 5 | Out-Null; break }
        catch { if ((Get-Date) -gt $deadline) { throw "emulator did not become healthy; see $logDir\emulator.err.log" } }
    } while ($true)
    Write-Host "    emulator healthy" -ForegroundColor Green

    # ---------- 3. telegram bot ----------
    Write-Host "==> Starting telegram bot (data: $tgData)" -ForegroundColor Cyan
    Set-E2eEnv "MOSTAQLK_TG_BOT_TOKEN" "123456789:e2e_dummytoken_for_local_emulator_only"
    Set-E2eEnv "MOSTAQLK_TG_BOT_API_URL" "http://127.0.0.1:$EmulatorPort"
    Set-E2eEnv "MOSTAQLK_TG_PLATFORM_API_URL" "http://127.0.0.1:$AdminPort"
    Set-E2eEnv "MOSTAQLK_TG_API_KEY" $apiKey
    Set-E2eEnv "MOSTAQLK_TG_DATA_ROOT" $tgData
    Set-E2eEnv "MOSTAQLK_TG_POLL_INTERVAL_SECONDS" "5"
    Set-E2eEnv "MOSTAQLK_FF_TELEGRAM_SAVED_QUERIES" "true"
    $tgDll = Join-Path $repoRoot "apps/telegram/bin/Debug/net11.0/MostaqlK.Telegram.dll"
    $tg = Start-Process dotnet -ArgumentList "`"$tgDll`"" -WorkingDirectory (Join-Path $repoRoot "apps/telegram") `
        -RedirectStandardOutput (Join-Path $logDir "telegram.out.log") -RedirectStandardError (Join-Path $logDir "telegram.err.log") `
        -PassThru -NoNewWindow
    $processes += $tg

    # wait for setMyCommands - proves polling + transport + menu registration are live
    $deadline = (Get-Date).AddMinutes(2)
    $menuSeen = $false
    do {
        Start-Sleep -Seconds 3
        try {
            $sent = Invoke-RestMethod "http://127.0.0.1:$EmulatorPort/__control/sent" -TimeoutSec 5
            if (@($sent.calls | Where-Object { $_.method -eq "setMyCommands" }).Count -ge 1) { $menuSeen = $true; break }
        } catch { }
        if ($tg.HasExited) { throw "telegram bot exited early; see $logDir\telegram.err.log" }
        if ((Get-Date) -gt $deadline) { throw "bot never registered its command menu; see $logDir\telegram.err.log" }
    } while ($true)
    Write-Host "    bot live (command menu registered)" -ForegroundColor Green

    # ---------- 4. E2E test ----------
    Write-Host "==> Running TelegramBotLiveTests (live lane - scraping may take several minutes)" -ForegroundColor Cyan
    Set-E2eEnv "MOSTAQLK_LIVE_INGESTION" "1"
    Set-E2eEnv "TG_E2E_EMULATOR_URL" "http://127.0.0.1:$EmulatorPort"
    Set-E2eEnv "TG_E2E_PLATFORM_API_URL" "http://127.0.0.1:$AdminPort"
    Set-E2eEnv "TG_E2E_API_KEY" $apiKey
    Set-E2eEnv "TG_E2E_DATA_ROOT" $tgData
    Set-E2eEnv "TG_E2E_CHAT_ID" "700001"
    Set-E2eEnv "ADMIN_E2E_URL" "http://127.0.0.1:$AdminPort"

    dotnet test (Join-Path $repoRoot "apps/admin/tests/MostaqlK.E2E/MostaqlK.E2E.csproj") `
        --filter "FullyQualifiedName~TelegramBotLiveTests" --output normal
    $exitCode = $LASTEXITCODE
}
finally {
    foreach ($p in $processes) {
        try { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } catch { }
    }
    Restore-E2eEnv
    Write-Host "`n==> Logs: $logDir" -ForegroundColor DarkGray
    if (-not $KeepData) {
        Write-Host "==> Data roots removed (pass -KeepData to retain): $workRoot" -ForegroundColor DarkGray
        try { Remove-Item -Recurse -Force $workRoot -ErrorAction SilentlyContinue } catch { }
    } else {
        Write-Host "==> Data roots kept: $workRoot" -ForegroundColor DarkGray
    }
}

exit $exitCode
