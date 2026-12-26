# Sync Blocks

Writings whose meaning lives in **more than one place**. The law (AGENTS.md
§19): blocks sync in
**meaning, not letters** — each home may phrase per its idiom; what must never
drift is what they
MEAN. An edit that changes one side's meaning updates **every row of that block
in the same
change**, and a moved anchor is re-anchored in that same change.

Row format: `location | line anchor | what this home carries`.

---

## Block: settings catalog mirror

Every persisted setting name, its scope, and its default is declared once in
code and mirrored once
in prose; `ParserTests` fails the build on drift.

| Location                                                                                                                                  | Line anchor                                                     | What this home carries                                                                            |
| ----------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `runtime/MostaqlK.Runtime/Features/Settings/` (`SettingsCatalog.Builtin`) & `packages/MostaqlK.Foundation/Core/Sources/` (`SettingsKeys`) | class members                                                   | The authoritative set of setting names, scopes (`SettingsDescriptor.Scope`), shapes, and defaults |
| `docs/reference/configuration-reference.md`                                                                                               | `## Full settings table` + "who owns a scope" rulings           | The readable mirror of the catalog — same names, scopes, storage column                           |
| `apps/admin/tools/ParserTests`                                                                                                            | `TestSettingsCallSiteScopesMatchCatalog` + catalog-mirror scans | The enforcement: call-site scopes must match the catalog; the doc mirror is checked               |

## Block: per-app version declarations

Each app's version number has several declaration homes that must tell one
story; the changelog's
released headings are the public record of the same numbers.

| Location                                              | Line anchor                                                                                                                       | What this home carries                                                                                                                                             |
| ----------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `apps/desktop/MostaqlK.Desktop.csproj`                | `Label="DesktopVersion"` property group (`ApplicationDisplayVersion` / `ApplicationVersion` / `Version` / `InformationalVersion`) | The MAUI Desktop version track (`1.0.4.devN`), bumped independently per `docs/releases.md`                                                                         |
| `apps/mobile/MostaqlK.Mobile.csproj`                  | `Label="MobileVersion"` property group (`ApplicationDisplayVersion` / `ApplicationVersion` / `Version` / `InformationalVersion`)  | The MAUI Mobile version track (`0.1.0.devN`), bumped independently per `docs/releases.md`                                                                          |
| `apps/desktop/CHANGELOG.md`                           | `## [X.Y.Z]` / `## [Unreleased]` headings                                                                                         | Desktop release history — the released Semver tags the dev series promotes into                                                                                    |
| `apps/mobile/CHANGELOG.md`                            | `## [X.Y.Z]` / `## [Unreleased — Mobile]` headings                                                                                | Mobile release history (`mobile-devN` headings)                                                                                                                    |
| `apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj` | `<Version>` property                                                                                                              | The Admin/shared-tiers SemVer (shared tiers version with Admin)                                                                                                    |
| `apps/admin/CHANGELOG.md`                             | `## [Unreleased]` / `## [X.Y.Z]` headings                                                                                         | Admin release history                                                                                                                                              |
| `apps/web/package.json`                               | `"version"` field                                                                                                                 | The web app's SemVer                                                                                                                                               |
| `apps/web/CHANGELOG.md`                               | `## [Unreleased]` / `## [X.Y.Z]` headings                                                                                         | Web release history                                                                                                                                                |
| `apps/telegram/MostaqlK.Telegram.csproj`              | `<Version>` property                                                                                                              | The Telegram bot SemVer (independent of Admin)                                                                                                                     |
| `apps/telegram/CHANGELOG.md`                          | `## [Unreleased]` / `## [X.Y.Z]` headings                                                                                         | Telegram bot release history                                                                                                                                       |
| `README.md` (repo root)                               | "Versioning & changelogs" table                                                                                                   | The index that routes readers to each app's declaration + changelog — update when an app or its convention changes                                                 |
| `docs/index.md`                                       | Surface × Version × Channel Matrix                                                                                                | The single documentation home for current per-surface versions — every other doc links here and never restates numbers (enforced by convention, not `ParserTests`) |

## Block: units catalog

Every reusable UI unit exists once in code and once as a catalog row; the
catalog drifting from the
tree is how duplicate components are born.

| Location                                                                                                                                                                                             | Line anchor                    | What this home carries                                                                                                                              |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `packages/MostaqlK.Maui.Shared/UI/` (`PlatformComponents/`, `PlatformConcepts/`, `DesignSystem/`) + `apps/desktop/Features/` + `apps/mobile/Features/` + `apps/web/src/ui \| components \| features` | the unit files                 | The actual reusable blocks                                                                                                                          |
| `docs/UNITS.md` (router) + `docs/units/{maui,shared,admin,telegram,web}.md`                                                                                                                          | the mechanism-grouped tables   | The catalog: mechanism, base type, purpose, status — updated in the same task that adds a unit, in the file owning that app/surface (AGENTS.md §14) |
| `docs/architecture/cross-platform-architecture.md` + `design/surfaces/`                                                                                                                              | architecture & prototype specs | The rules a unit must satisfy (naming, anatomy, AutomationIds)                                                                                      |
