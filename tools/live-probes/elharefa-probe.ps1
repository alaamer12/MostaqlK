# elharefa-probe.ps1 - Tier 1 (Requests/HttpClient) live probe for elharefa.com.
#
# GROUND TRUTH (verified live 2026-12-26, amended 2026-12-27): elharefa is an Angular
# SPA with NO SSR - every route returns the same ~19KB app shell. Real data lives on
# the public JSON API at api.elharefa.com:
#   listing (production): GET api.elharefa.com/jobs?Index={i}&Size={n}  (full payloads)
#   listing (this probe) : https://www.elharefa.com/jobs-sitemap.xml  (<loc> permalinks)
#   detail  : https://api.elharefa.com/jobs/find-by-permalink/{slug}  (full JSON job;
#             permaLink is often Arabic - always URI-escape it)
#   owner   : /clients/{id} is 401 (auth-gated) - owner fields stay empty.
# This probe therefore runs the engine's sitemap+jsonapi mode, not HTML scraping.
# Outputs: scratch/live-probes/elharefa/{listing.html,listing.json,detail-api.json,
#           detail.json,field-inventory.json,summary.txt}
# Exit: 0 pass, 1 error, 2 anti-bot block, 3 no detail links.
[CmdletBinding()]
param(
    [string]$ListingUrl = "https://www.elharefa.com/jobs-sitemap.xml",
    [string]$OfflineListingHtml,
    [string]$OfflineDetailHtml,
    [string]$OfflineDetailUrl,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
$probeDir = $PSScriptRoot
$engine = Join-Path $probeDir 'engine\ProbeEngine.cs'
if (-not (Test-Path $engine)) { throw "probe engine not found: $engine" }

if (-not $OutDir) {
    $repoRoot = $probeDir
    while ($repoRoot -and -not (Test-Path (Join-Path $repoRoot 'MostaqlK.slnx'))) {
        $repoRoot = Split-Path -Parent $repoRoot
    }
    $OutDir = Join-Path $repoRoot 'scratch\live-probes\elharefa'
}
New-Item -ItemType Directory -Force $OutDir | Out-Null

$config = [ordered]@{
    source               = 'elharefa'
    transport            = 'requests'
    listingKind          = 'sitemap'
    listingUrl           = $ListingUrl
    offlineListingHtml   = $OfflineListingHtml
    offlineDetailHtml    = $OfflineDetailHtml
    offlineDetailUrl     = $OfflineDetailUrl
    # Job permalinks look like /en/jobs/o/{slug}-{12 hex chars}
    detailLinkPatterns   = @('/jobs/o/[a-z0-9-]+-[0-9a-f]{8,16}')
    detailApiUrlTemplate = 'https://api.elharefa.com/jobs/find-by-permalink/{permalink}'
    canonicalJson        = [ordered]@{
        id           = 'id'
        title        = 'title'
        description  = 'details'
        status       = 'status'
        jobType      = 'jobType'
        category     = 'category'
        experience   = 'experience'
        commitment   = 'commitment'
        duration     = 'duration'
        budgetFrom   = 'budgetFrom'
        budgetTo     = 'budgetTo'
        currency     = 'currency'
        totalProposals = 'totalProposals'
        deadline     = 'deadline'
        permaLink    = 'permaLink'
        created      = 'created'
    }
}

$configPath = Join-Path $OutDir 'probe-config.json'
$config | ConvertTo-Json -Depth 10 | Set-Content -Path $configPath -Encoding utf8

& dotnet run $engine -- $configPath $OutDir
exit $LASTEXITCODE
