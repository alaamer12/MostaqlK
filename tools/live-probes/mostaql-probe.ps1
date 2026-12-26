# mostaql-probe.ps1 - Tier 1 (Requests/HttpClient) live probe for mostaql.com.
# Two-stage: discover the latest live project URL from the listing page, then fetch
# and losslessly parse that project's detail page. Zero hardcoded project URLs.
# Outputs: scratch/live-probes/mostaql/{listing,detail}.{html,json}, field-inventory.json, summary.txt
# Exit: 0 pass, 1 error, 2 anti-bot block, 3 no detail links.
[CmdletBinding()]
param(
    [string]$ListingUrl = "https://mostaql.com/projects",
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
    $OutDir = Join-Path $repoRoot 'scratch\live-probes\mostaql'
}
New-Item -ItemType Directory -Force $OutDir | Out-Null

$config = [ordered]@{
    source               = 'mostaql'
    transport            = 'requests'
    listingUrl           = $ListingUrl
    offlineListingHtml   = $OfflineListingHtml
    offlineDetailHtml    = $OfflineDetailHtml
    offlineDetailUrl     = $OfflineDetailUrl
    detailLinkXPath      = "//a[contains(@href,'/project/')]"
    detailLinkPatterns   = @('/project/\d+')
    cardXPath            = "//*[contains(@class,'project-row')]"
    canonical            = [ordered]@{
        title       = @("//h1", "//*[@data-page-title]", "//h1[contains(@class,'title')]")
        description = @(
            "//*[@id='projectDetailsTab']//*[contains(@class,'text-wrapper-div')]",
            "//*[@id='project-brief-panel']//*[contains(@class,'text-wrapper-div')]",
            "//*[contains(@class,'project-details')]//*[contains(@class,'text-wrapper-div')]"
        )
    }
    attributeRows       = @(
        @{
            section = 'detail'
            rowXPath = "//*[@id='project-meta-panel']//*[contains(concat(' ',normalize-space(@class),' '),' meta-row ')]"
        },
        @{
            section = 'client'
            rowXPath = "//*[contains(@class,'profile_card') or contains(@class,'profile-card')]//*[contains(@class,'justify-between')]"
        }
    )
    skillHrefSubstrings = @('/skills/', 'skill=', '/tag/')
}

$configPath = Join-Path $OutDir 'probe-config.json'
$config | ConvertTo-Json -Depth 10 | Set-Content -Path $configPath -Encoding utf8

& dotnet run $engine -- $configPath $OutDir
exit $LASTEXITCODE
