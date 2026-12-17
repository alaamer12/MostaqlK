# Clean the project
Write-Host "Cleaning MostaqlK..." -ForegroundColor Cyan
dotnet clean apps/desktop/MostaqlK.Desktop.csproj
dotnet clean MostaqlK.UITests/MostaqlK.UITests.csproj
Write-Host "Clean successful!" -ForegroundColor Green
