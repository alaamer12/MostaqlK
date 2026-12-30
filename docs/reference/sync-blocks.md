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

## Block: feature-flag registry mirror

Every flag's key, tier, kind, status, expiry, deliverables, and dossier
pointer is declared once in its
tier-owned catalog and mirrored once in the generated registry; a flag that
exists in code but not in the
registry (or vice versa) is drift the gates fail on.

| Location                                                                                                                                          | Line anchor                                        | What this home carries                                                                                                                                        |
| ------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/` (`MostaqlKFlags.cs`, `LegacyAliases.cs`) + `apps/mobile/Features/Flags/MobileFlags.cs` + `apps/telegram/FeatureFlags/TelegramFlags.cs` + `apps/admin/src/MostaqlK.Admin/FeatureFlags/AdminFlags.cs` | the catalog class members                          | The authoritative flag keys per tier/host, their `FeatureFlagDeclaration` metadata, and the legacy-name alias map (removed in Phase 8)                        |
| `docs/feature-flags/README.md`                                                                                                                    | `<!-- ff-registry:start -->` … `<!-- ff-registry:end -->` | The generated registry table — regenerate via `ff_check.py --write-registry`; never hand-edit rows between the markers except for non-dossier-backed flags |
| `docs/feature-flags/{flag-key}/index.md`                                                                                                          | the per-flag dossier folders                       | One dossier per catalog flag (full 17-field form, `FeatureFlagGate` G7-enforced — stricter than `ff.config.json`'s `dossier_required_for` tool minimum) — status, targeting, cleanup ticket, `## Platform matrix` for multi-platform flags |
| `ff.config.json` (repo root)                                                                                                                      | `tier`, `dossier_required_for`, vocabularies       | The scale-tier contract the drift checker enforces (status enum, required fields, controlled vocabulary)                                                      |
| `apps/admin/tools/ParserTests/FeatureFlagGate.cs`                                                                                                | the gate itself                                    | The in-repo enforcement: registry/catalog/dossier/index.md alignment — a catalog flag missing from the registry fails the build                               |

## Block: access vessel & configuration bounds

Every gated decision is owned once by an `IAccessSoul` at a fixed tier, and
every bounded setting is owned once by a `ConfigBoundConstraint` layer —
surfaces consume verdicts/resolutions, never re-implement precedence or
clamps.

| Location                                                                                                                          | Line anchor                                             | What this home carries                                                                                                              |
| --------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| `packages/MostaqlK.Foundation/Core/Access/` (`AccessPipeline`, `IAccessSoul`, `AccessVerdict`, `AccessContext`, snapshot records) | the vessel files                                        | The tier-ordered, zero-I/O decision engine and its verdict/remediation unions (Dunet `[Union]`, Foundation-only reference)            |
| `packages/MostaqlK.Foundation/Core/Configuration/` (`EffectiveConfigResolver`, `NumericBound`, `ConfigBoundConstraint`, `ConfigClampOutcome`, `EffectiveNumericResolution`) | the resolver files                           | The six-layer intersection law, tie-break attribution, and disjoint fail-closed semantics                                           |
| `packages/MostaqlK.Capabilities/Core/Access/` (six souls) + `Core/ConfigBounds/` (surface envelopes + `PlanConfigBoundsContributor`) | the soul/envelope files                            | The concrete authorities per tier (flag/security/host/capability/entitlement/quota) and per-surface bounds as data                 |
| `sources/*/ISourceDescriptor` bounds (`MaxRequestsPerMinute`, transport ceilings) + `runtime` `SourcePipelineFactory` enforcement | descriptor members + factory clamp call sites          | Source tolerance ceilings consumed as the Tier-2 `Source` bound layer; enforcement points resolve through `EffectiveConfigResolver` |
| `apps/admin` entitlement schema (`billing_plans`, `plan_*`, `subject_*`, `upgrade_callback_intents`) + `AccessApiModule`          | schema module + API endpoints                          | The Tier-50/60 snapshot authority and the HTTP problem mapping for verdicts (`402`/`403`/`404`/`422`/`429`/`501`)                   |
| `apps/admin/tools/ParserTests/AccessVesselGate.cs` + golden matrices in Engine.Tests                                               | the gate + test files                                  | Mechanical bans (Dunet outside Foundation, domain literals in `Core/Access`, magic-number clamps) and the precedence/bounds matrices |
| `packages/MostaqlK.Maui.Shared/UI/Access/` + `apps/telegram/Access/TelegramAccessRenderer.cs` + `apps/admin` `Access.razor`/`AccessGate.razor` + `AccessPipelineComposition`/`IAccessVerdictFacade` (Capabilities) + `LocalEntitlementSnapshotCache` (Runtime) | the surface gate files + composition seam | The single consumption path for verdicts per host — Hidden→zero-leak, CTA only on RequiresUpgrade/QuotaExceeded; hosts never re-derive precedence |
| [`../architecture/access-and-configuration-bounds.md`](../architecture/access-and-configuration-bounds.md) + [`../decisions/adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md`](../decisions/adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md) | the spec + ADR                                          | The binding semantics both engines implement — change code and spec in the same task                                               |
