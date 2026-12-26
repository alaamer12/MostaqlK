# Releases, Branches & Channels

> Authoritative model for Git branches (`main` vs `canary`), build channels
> (`stable` vs `canary`), independent surface versions, and feature lifecycle
> badges.
> Synchronized with
> [`reference/sync-blocks.md`](reference/sync-blocks.md#block-per-app-version-declarations)
> and enforced by
> [`VersionContract.cs`](../apps/admin/tools/ParserTests/VersionContract.cs).

## 1. Branch & Channel Truth (No Folder Duplication)

Documentation and design prototypes are **never duplicated into `main/`,
`canary/`, or `v1/`..`v4/` directories**. Instead:

1. **Git branches are the live branch truth:**
   - **`main` (Stable Channel):** Production releases (`v{Version}`). Advances
     only via owner-approved merge from `canary`.
   - **`canary` (Canary Channel):** Active integration branch. All new features
     land here first; CI publishes GitHub prereleases
     (`v{ApplicationDisplayVersion}-canary`).
   - **Feature / audit branches (e.g. `canary-all`):** Run the full `quality`
     gate job in CI without publishing releases
     ([`.github/workflows/build-and-release.yml`](../.github/workflows/build-and-release.yml)).
2. **Runtime channel isolation (`ChannelIdentity`):**
   - Compiled via `-p:Channel=canary` vs `-p:Channel=stable` using per-variant
     files (`ChannelIdentity.Canary.cs` / `ChannelIdentity.Stable.cs`) in
     [`packages/MostaqlK.Foundation/Core/Platform/`](../packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.cs).
   - Canary builds append `.Canary` to every persistent OS identity (data root
     `%LocalAppData%\MostaqlK.Canary`, mutexes, AppInstance key, AUMID, toast
     COM CLSID, HKCU Run entry, tray temp dir) so Stable and Canary run
     side-by-side safely.
   - Canary carries the newest SQLite schema (`mostaqlk.sv{N}.db`); an older
     `main` build never opens a Canary schema DB.

## 2. Independent Surface Versioning

**Desktop** (`apps/desktop`) and **Mobile** (`apps/mobile`) are separate
`.NET 11 MAUI` hosts over shared
[`packages/MostaqlK.Maui.Shared`](../packages/MostaqlK.Maui.Shared/MostaqlK.Maui.Shared.csproj),
with **independent version numbers and release lifecycles**:

| Surface                         | Package / Project                                                                                     | Version Authority                                                                                | Format                                                                                                            | Changelog                                                     |
| ------------------------------- | ----------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------- |
| **Desktop**                     | [`apps/desktop`](../apps/desktop/MostaqlK.Desktop.csproj) (`net11.0-windows*`, `net11.0-maccatalyst`) | `<PropertyGroup Label="DesktopVersion">` in `MostaqlK.Desktop.csproj`                            | `MAJOR.MINOR.PATCH.dev{n}` (`ApplicationDisplayVersion`, `InformationalVersion`, `ApplicationVersion`, `Version`) | [`apps/desktop/CHANGELOG.md`](../apps/desktop/CHANGELOG.md)   |
| **Mobile**                      | [`apps/mobile`](../apps/mobile/MostaqlK.Mobile.csproj) (`net11.0-android`, `net11.0-ios`)             | `<PropertyGroup Label="MobileVersion">` in `MostaqlK.Mobile.csproj`                              | `MAJOR.MINOR.PATCH.dev{n}` (`ApplicationDisplayVersion`, `InformationalVersion`, `ApplicationVersion`, `Version`) | [`apps/mobile/CHANGELOG.md`](../apps/mobile/CHANGELOG.md)     |
| **Admin + Shared `.NET` Tiers** | `apps/admin` + `packages/`, `capabilities/`, `runtime/`, `sources/`                                   | `<Version>` in [`MostaqlK.Admin.csproj`](../apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj) | SemVer                                                                                                            | [`apps/admin/CHANGELOG.md`](../apps/admin/CHANGELOG.md)       |
| **Web & Academy**               | `apps/web`                                                                                            | `"version"` in [`package.json`](../apps/web/package.json)                                        | SemVer                                                                                                            | [`apps/web/CHANGELOG.md`](../apps/web/CHANGELOG.md)           |
| **Telegram Bot**                | `apps/telegram` (`net11.0` headless)                                                                  | `<Version>` in [`MostaqlK.Telegram.csproj`](../apps/telegram/MostaqlK.Telegram.csproj)           | SemVer                                                                                                            | [`apps/telegram/CHANGELOG.md`](../apps/telegram/CHANGELOG.md) |

> Live version numbers live only in the [`index.md`](index.md) Surface ×
> Version × Channel matrix — this table owns authority, format, and changelog
> routing, not current values.

### Release Rules

- Any rebuild-worthy change **must** increment the owning surface's version
  properties (`ApplicationDisplayVersion`, `InformationalVersion`,
  `ApplicationVersion`, and assembly/file versions where applicable) **and**
  add an entry in that app's `CHANGELOG.md` in the same change.
- Root [`CHANGELOG.md`](../CHANGELOG.md) is an index only — never append
  entries there.
- Desktop releases run through
  [`apps/desktop/scripts/github-release.ps1`](../apps/desktop/scripts/github-release.ps1)
  / [`release-windows.ps1`](../apps/desktop/scripts/release-windows.ps1);
  Mobile builds run through
  [`apps/desktop/scripts/release-mobile.ps1`](../apps/desktop/scripts/release-mobile.ps1).

## 3. Lifecycle Status Badges

Every screen in [`pages/`](pages/index.md), feature in
[`features/`](features/index.md), and prototype in
[`../design/`](../design/index.md) carries one of four statuses:

| Badge            | Meaning                                                                           |
| ---------------- | --------------------------------------------------------------------------------- |
| `shipped (main)` | Live on `main` stable release as well as `canary`                                 |
| `canary`         | Implemented and active on `canary` integration builds; not yet promoted to `main` |
| `planned`        | Approved design or roadmap specification not yet wired into production code       |
| `deferred`       | Explicitly held behind an open decision or hardware/verification gate             |
