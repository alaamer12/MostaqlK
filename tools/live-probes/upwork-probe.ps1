# upwork-probe.ps1 - Tier 2 (Cffi / Loxifi.CurlImpersonate Chrome152) live probe for upwork.com.
# The ONLY source requiring Tier 2 CFFI - HttpClient is bot-blocked on nx/search/jobs.
# Two-stage: discover the latest live job URL from the recency-sorted search page, then
# fetch and losslessly parse that job's detail page. Zero hardcoded job URLs.
# Selectors are UNVERIFIED seeds from UpworkSelectors.cs - the live run freezes ground truth.
# Outputs: scratch/live-probes/upwork/{listing,detail}.{html,json}, field-inventory.json, summary.txt
# Exit: 0 pass, 1 error, 2 anti-bot block, 3 no detail links.
[CmdletBinding()]
param(
    [string]$ListingUrl = "https://www.upwork.com/nx/search/jobs?sort=recency&page=1&per_page=50",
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
    $OutDir = Join-Path $repoRoot 'scratch\live-probes\upwork'
}
New-Item -ItemType Directory -Force $OutDir | Out-Null

$config = [ordered]@{
    source               = 'upwork'
    transport            = 'cffi'
    listingUrl           = $ListingUrl
    offlineListingHtml   = $OfflineListingHtml
    offlineDetailHtml    = $OfflineDetailHtml
    offlineDetailUrl     = $OfflineDetailUrl
    # Canonical job links: /jobs/{slug}_~{id}; the /jobs/~{id} fetch shortcut also counts.
    detailLinkXPath      = "//a[@href]"
    detailLinkPatterns   = @('/jobs/[^"''<>\s]*_~\d+', '/jobs/~\d+')
    cardXPath            = "//*[contains(@data-test,'JobTile') or contains(@class,'job-tile')]"
    canonical            = [ordered]@{
        title       = @("//h1", "//*[@data-test='job-title']", "//h1[contains(@class,'job')]" )
        description = @(
            "//*[contains(@class,'job-description')]",
            "//*[@data-test='job-description']",
            "//section[contains(@class,'job-details')]"
        )
    }
    attributeRows       = @(
        @{
            section    = 'detail'
            rowXPath   = "//div[contains(@class,'job-details--label')]/.."
            labelXPath = ".//*[contains(@class,'job-details--label')]"
            valueXPath = ".//*[contains(@class,'job-details--value')]"
        },
        @{
            section    = 'client'
            rowXPath   = "//*[contains(@class,'client') and (.//*[contains(@class,'label')] or .//*[contains(@class,'value')])]//*[self::div or self::li]"
        }
    )
    skillHrefSubstrings = @('/skills/')
}

$configPath = Join-Path $OutDir 'probe-config.json'
$config | ConvertTo-Json -Depth 10 | Set-Content -Path $configPath -Encoding utf8

& dotnet run $engine -- $configPath $OutDir
exit $LASTEXITCODE
