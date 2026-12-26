# Run the application with Hot Reload (dotnet watch)
param (
    [Parameter(Mandatory=$false)]
    [ValidateSet("Windows", "Android", "iOS")]
    [string]$Platform = "Android",

    [Parameter(Mandatory=$false)]
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

# Enable polling file watcher to prevent Windows kernel buffer overflow during Android Java/DEX builds
$env:DOTNET_USE_POLLING_FILE_WATCHER = "1"

$tfm = switch ($Platform) {
    "Windows" { "net11.0-windows10.0.19041.0" }
    "Android" { "net11.0-android" }
    "iOS"     { "net11.0-ios" }
}
$project = switch ($Platform) {
    "Windows" { "apps/desktop/MostaqlK.Desktop.csproj" }
    "Android" { "apps/mobile/MostaqlK.Mobile.csproj" }
    "iOS"     { "apps/mobile/MostaqlK.Mobile.csproj" }
}

Write-Host "Watching MostaqlK for $Platform ($Configuration) with Hot Reload (Polling File Watcher enabled)..." -ForegroundColor Cyan
dotnet watch --project $project -f $tfm -c $Configuration
