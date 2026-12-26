# run-all.ps1 - runs all four live probes in plan order and reports a pass/fail table.
# Order matters (plan Phase 1): mostaql + nafezly FIRST (baseline validation),
# then elharefa + upwork (new-source ground truth).
# Exit: 0 only when every probe exits 0.
[CmdletBinding()]
param(
    [string[]]$Only,
    [string]$ListingUrlOverride
)

$ErrorActionPreference = 'Continue'
$probeDir = $PSScriptRoot

$probes = @(
    @{ Name = 'mostaql';  Script = 'mostaql-probe.ps1';  Tier = 1 },
    @{ Name = 'nafezly';  Script = 'nafezly-probe.ps1';  Tier = 1 },
    @{ Name = 'elharefa'; Script = 'elharefa-probe.ps1'; Tier = 1 },
    @{ Name = 'upwork';   Script = 'upwork-probe.ps1';   Tier = 2 }
)

if ($Only) { $probes = $probes | Where-Object { $Only -contains $_.Name } }
if (-not $probes) { throw "no probes selected" }

$results = @()
foreach ($p in $probes) {
    Write-Host ""
    Write-Host "=== $($p.Name) (Tier $($p.Tier)) ===" -ForegroundColor Cyan
    $scriptPath = Join-Path $probeDir $p.Script
    $probeArgs = @{}
    if ($ListingUrlOverride) { $probeArgs['ListingUrl'] = $ListingUrlOverride }
    & $scriptPath @probeArgs
    $code = $LASTEXITCODE
    $status = if ($code -eq 0) { 'PASS' } elseif ($code -eq 2) { 'BLOCKED' } else { "FAIL($code)" }
    $results += [pscustomobject]@{ Probe = $p.Name; Tier = $p.Tier; Exit = $code; Status = $status }
}

Write-Host ""
Write-Host "=== live-probe summary ===" -ForegroundColor Cyan
$results | Format-Table -AutoSize

$failed = $results | Where-Object { $_.Exit -ne 0 }
if ($failed) { exit 1 }
exit 0
