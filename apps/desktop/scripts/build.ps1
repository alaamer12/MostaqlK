# Build the project
param (
    [Parameter(Mandatory=$false)]
    [ValidateSet("Windows", "macOS", "Android", "iOS", "Linux", "All")]
    [string]$Platform = "Windows",

    [Parameter(Mandatory=$false)]
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [Parameter(Mandatory=$false)]
    [ValidateSet("stable", "canary")]
    [string]$Channel = "stable"
)

switch ($Platform) {
    "Windows" {
        Write-Host "Building MostaqlK for Windows ($Configuration, channel: $Channel)..." -ForegroundColor Cyan
        # NOTE: no -p:TargetFrameworks= here — that global leaks into the shared tier
        # libraries' implicit restore and breaks them (NETSDK1005). -f alone is enough
        # for a RID-less build; see release-windows.ps1 for the publish variant.
        dotnet build apps/desktop/MostaqlK.Desktop.csproj -f net11.0-windows10.0.19041.0 -c $Configuration -p:Channel=$Channel
    }
    "macOS" {
        & "$PSScriptRoot\build-macos.ps1" -Configuration $Configuration
    }
    "Android" {
        Write-Host "Building MostaqlK for Android ($Configuration)..." -ForegroundColor Cyan
        dotnet build apps/mobile/MostaqlK.Mobile.csproj -f net11.0-android -c $Configuration -p:Channel=$Channel
    }
    "iOS" {
        Write-Host "Building MostaqlK for iOS ($Configuration)..." -ForegroundColor Cyan
        dotnet build apps/mobile/MostaqlK.Mobile.csproj -f net11.0-ios -c $Configuration -p:Channel=$Channel
    }
    "Linux" {
        & "$PSScriptRoot\build-linux.ps1"
    }
    "All" {
        Write-Host "Building MostaqlK for All Platforms ($Configuration)..." -ForegroundColor Cyan
        dotnet build apps/desktop/MostaqlK.Desktop.csproj -c $Configuration
    }
}

if ($LASTEXITCODE -eq 0) {
    Write-Host "Build successful!" -ForegroundColor Green
} else {
    Write-Host "Build failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}
