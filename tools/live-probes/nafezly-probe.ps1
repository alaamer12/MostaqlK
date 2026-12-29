# nafezly-probe.ps1 - Tier 1 (Requests/HttpClient) live probe for nafezly.com.
# Two-stage: discover the latest live project URL from the listing page, then fetch
# and losslessly parse that project's detail page. Zero hardcoded project URLs.
# Outputs: scratch/live-probes/nafezly/{listing,detail}.{html,json}, field-inventory.json, summary.txt
# Exit: 0 pass, 1 error, 2 anti-bot block, 3 no detail links.
[CmdletBinding()]
param(
    [string]$ListingUrl = "https://nafezly.com/projects",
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
    $OutDir = Join-Path $repoRoot 'scratch\live-probes\nafezly'
}
New-Item -ItemType Directory -Force $OutDir | Out-Null

$config = [ordered]@{
    source               = 'nafezly'
    transport            = 'requests'
    listingUrl           = $ListingUrl
    offlineListingHtml   = $OfflineListingHtml
    offlineDetailHtml    = $OfflineDetailHtml
    offlineDetailUrl     = $OfflineDetailUrl
    detailLinkXPath      = "//a[contains(@href,'/project/')]"
    detailLinkPatterns   = @('/project/\d+')
    cardXPath            = "//*[contains(@class,'project-box')]"
    canonical            = [ordered]@{
        title       = @("//h1", "//*[@property='og:title']")
        description = @(
            "//*[@property='og:description']",
            "//*[@name='description']",
            "//main//*[contains(@class,'naskh')]"
        )
    }
    attributeRows       = @(
        @{
            section    = 'detail'
            rowXPath   = "//div[contains(concat(' ',normalize-space(@class),' '),' row ')][.//*[contains(@class,'text-right')]][.//*[contains(@class,'font-1')]][not(.//div[contains(concat(' ',normalize-space(@class),' '),' row ')])]"
            labelXPath = ".//*[contains(@class,'text-right')]"
            valueXPath = ".//*[contains(@class,'font-1')]"
        }
    )
    skillHrefSubstrings = @('/projects/skill/')
}

$configPath = Join-Path $OutDir 'probe-config.json'
$config | ConvertTo-Json -Depth 10 | Set-Content -Path $configPath -Encoding utf8

& dotnet run $engine -- $configPath $OutDir
exit $LASTEXITCODE
