# MostaqlK Desktop & Mobile (`apps/maui`)

The native `.NET MAUI` client for MostaqlK (Windows desktop primary target, plus Android / iOS / MacCatalyst). Monitors multiple freelance platforms via the isolated `sources/MostaqlK.Sources.*` adapters and shared `packages/`, `capabilities/`, and `runtime/` assemblies, stores data locally in SQLite (`FTS5`), and delivers native desktop toast notifications.

**Version:** Independent Desktop (`Label="DesktopVersion"`, `1.0.4.devN`) and Mobile (`Label="MobileVersion"`, `0.1.0.devN`) `MAJOR.MINOR.PATCH.TAG{n}` groups in `MostaqlK.csproj`; CI publishes canary prereleases and stable releases per branch (`docs/releases.md`). Release history: [`CHANGELOG.md`](CHANGELOG.md) (this directory). Docs home: [`../../docs/index.md`](../../docs/index.md) · Postmortems: [`../../docs/postmortems/`](../../docs/postmortems/index.md) · App ADR: [`../../docs/decisions/adr/maui/`](../../docs/decisions/adr/maui/index.md) · Prototypes: [`../../design/index.md`](../../design/index.md).

## Quick Start

From the repository root:

```powershell
.\start.ps1 desktop
```

Or directly via `apps/maui/scripts/run.ps1`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File apps\maui\scripts\run.ps1 -Platform Windows
```

## Directory Layout

- `MostaqlK.csproj` — MAUI multi-target project (`net10.0-windows10.0.19041.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst`)
- `Core/`, `Features/`, `Infrastructure/`, `Platforms/`, `Resources/`, `Services/`, `UI/` — App source code & XAML
- `MostaqlK.UITests/` — Appium / UIA desktop UI tests
- `scripts/` — Build, run, watch, clean, and release PowerShell scripts
- `tools/` — MAUI-specific diagnostics, visual parity tooling, `CrashPathTests`, `DbMigrationTests`, `ToastLab`, `ErrorHandlingAudit`

## Build & Verify

```powershell
# Windows Canary build
dotnet build apps\maui\MostaqlK.csproj -f net10.0-windows10.0.19041.0 -c Debug -p:Channel=canary

# Headless crash-path and DB migration checks
dotnet run --project apps\maui\tools\CrashPathTests
dotnet run --project apps\maui\tools\DbMigrationTests
```

