---
key: rel.sources.upwork.enabled
title: Upwork source rollout (Desktop-Canary reference)
status: draft
mode: soft-gate
type: release
scope: full
platforms: desktop
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-02-24
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket: SRC-101
parent: ops.sources.module.enabled
flag_source: MostaqlKFlags.RelSourcesUpwork (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); rollout targeting via ff_targeting_rules
safe_default: off
---

# Upwork source rollout (Desktop-Canary reference)

> **Quick card.** State: `draft` · Mode: `soft-gate` · Owner: platform · Review by: 2027-02-24
> **Close:** flag OFF (default) — the Upwork source is invisible: no pipeline,
> no feed rows, no API listing, `/fc` surfaces report it unsupported-by-rollout.
> **Reopen:** add/enable a targeting rule for the desired surface+channel
> (Desktop-Canary first), then widen per the rollout plan. No code change is
> ever needed to promote. Full steps below.

## What it is

The release/rollout flag for the third monitored source, Upwork
(`SourceId` `upwork`), and the **reference walkthrough** for adding any new
source under the `/ff` × `/fc` matrix: one self-contained
`sources/MostaqlK.Sources.Upwork/` module, one catalog definition, one
mount line per host that should carry it, and zero edits to shared code.
Boundaries: it does not gate the sources module itself
(`ops.sources.module.enabled` is its parent ceiling) and it is not an ops
kill switch — once rolled out it stays on until retired via SRC-101.

## Why it is flagged / closed (decision record)

- **Date and decider:** 2026-12-26, platform architecture review
  ([`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) Phase 6, ADR
  `ff-scale-and-fc-matrix-architecture.md`).
- **Reason:** Upwork is the first source whose capability surface diverges
  materially (connects/billing model, different schema columns); shipping it
  dark on Desktop-Canary proves the OCP mount before any other host carries
  it.
- **Conditions to reopen:** Desktop-Canary soak completes; then widen
 autonomous targeting per platform row.
- **Known risks or blockers:** none — the flag's safe default is `off`, so
  an absent rule is indistinguishable from "not shipped yet".

## Design notes — the OCP walkthrough

Adding `upwork` required **zero shared-code edits**. The complete change set:

### 1. `sources/MostaqlK.Sources.Upwork/` — self-contained module

Mirrors `MostaqlK.Sources.Mostaql`/`Nafezly` exactly; everything
Upwork-specific lives inside the project:

| Piece | File (inside the new project) | Contract |
|---|---|---|
| Descriptor | `UpworkSource.cs` | `ISourceDescriptor` — id `upwork`, brands, lexicon (`LanguagePacks`), `CapabilityManifest` (`/fc` declarations incl. `Exclusive` capabilities like connects-cost), `SchemaMap`, `FilterFacets` |
| Composition | `UpworkModule.cs` + `UpworkSourceRegistration.AddUpworkSource()` | `ISourceModule` + `AddSingleton<ISourceDescriptor>` + module services (`ISourceDiscovery`, `ISourceEnrichment`, mint/probe/profile-read as needed) |
| Parsing/IO | fetcher, strategies, selectors | module-internal; never registered as shared `IListingStrategy`/`IDetailStrategy` |
| csproj | `MostaqlK.Sources.Upwork.csproj` | references Types/Foundation/Capabilities/Runtime only — `TopologyBoundaryGate` enforces |

### 2. Flag definition — one catalog row

`MostaqlKFlags.RelSourcesUpwork` (`rel.sources.upwork.enabled`,
`FlagType.Release`, `SafeDefault off`, parent `OpsSourcesModule`,
cleanup ticket `SRC-101`) — already merged into every host's
`FlagCatalog` via `MobileFlags.Catalog`/`AdminFlags.Catalog`/
`TelegramFlags.Catalog` → `MostaqlKFlags.Catalog`.

### 3. Mount — one line per host that carries it

```csharp
// apps/desktop/MauiProgram.cs (Option A: desktop-only mount)
builder.Services.AddUpworkSource();   // after AddMostaqlSource/AddNafezlySource
```

Everything downstream is already generic:

- `SourceRegistry` is built from `IEnumerable<ISourceDescriptor>` — Upwork
  appears with no registry edit.
- `SourcePipelineOrchestrator` builds a pipeline per descriptor that has
  discovery+enrichment — Upwork gets poll/pool/tasks for free.
- `PlatformEnablement.IsEnabled` ANDs the user switch with
  `ISourcesFeatureFacade.IsSourceEnabled` → `rel.sources.upwork.enabled`
  under the `ops.sources.module` ceiling — **the rollout flag is the gate**;
  flag off ⇒ `PlatformEnabled=false` ⇒ network silence, UI row disabled,
  admin/API surfaces omit it.
- Admin derives `IPlatformDescriptor` from every registered
  `ISourceDescriptor` — `/admin/parity` and Platform API v1 pick Upwork up
  with no admin edit (on hosts that mount it).
- `/fc`: `CapabilityEvaluator`/`LexiconResolver`/`DetailSchemaRenderer`/
  `SourcesApiModule` resolve Upwork's manifest, lexicon, and `Exclusive`
  capabilities dynamically — no per-source branches exist.

### 4. Targeting — `AllowWhen` / `DenyAllRemaining` in rule form

The plan's `AllowWhen(MauiDesktop, Canary, upwork)` + `DenyAllRemaining()`
maps onto `FlagTargetingRule` axes (`Surface`, `Channel`, `SourceId`,
`Environment`, `MinAppVersion`, `RolloutPermille`,
`RequiredCapabilities`) persisted in `ff_targeting_rules` and managed via
`PATCH /api/v1/admin/flags/{key}`:

```jsonc
// AllowWhen(MauiDesktop, Canary, upwork)
{ "priority": 10, "enabled": true,
  "surface": "maui_desktop", "channel": "canary", "sourceId": "upwork",
  "rolloutPermille": 10000 }
// DenyAllRemaining(): no catch-all rule + safeDefault=false ⇒ every
// non-matching context evaluates OFF (fail-closed baseline declaration).
```

Evaluation order (`RuntimeFeatureFlagEvaluator.Evaluate`): ancestor ceiling
(`ops.sources.module`) → live override → env → source snapshot → rules →
safe default. A rule hit returns ON only for Desktop-Canary; Mobile,
Admin, Telegram, Web, and Stable-channel Desktop all fall through to the
`off` default.

### 5. Mount options

- **Option A — Desktop-only mount (this rollout):** `AddUpworkSource()`
  only in `apps/desktop/MauiProgram.cs`. Mobile/Admin/Telegram/Web never
  register the descriptor, so the flag is belt-and-suspenders there.
  Promotion to another host = one mount line + a widened targeting rule.
- **Option B — universal mount (recommended end-state):** `AddUpworkSource()`
  in both MAUI hosts (and admin if desired); the `rel.sources.upwork.enabled`
  targeting rules alone decide per surface+channel. Zero rewire when
  promoting — the flag *is* the launch control. Adopted once the Desktop
  canary proves the module.

## Current state and scope

`draft` — flag defined, catalog-merged, default `off`, parent
`ops.sources.module.enabled`. The Upwork module itself is the Phase 6
reference artifact; until it lands, the flag simply never matches a mounted
source (harmless no-op).

## Platform matrix

| Platform | Shipped builds contain code? | Min version / channel | How it is closed | Propagation latency | Reopen needs a release? |
|----------|------------------------------|-----------------------|------------------|---------------------|-------------------------|
| desktop | canary builds will contain the module once mounted; stable does not | canary channel only (targeting rule) | targeting rule removal / flag override | next evaluation tick | no — flag/rule flip only |
| mobile | no — module not mounted (Option A) | — | n/a | — | mount line + release when promoted |
| admin | no — module not mounted | — | n/a | — | mount line + release when promoted |
| telegram | no — module not mounted | — | n/a | — | mount line + release when promoted |
| web | n/a — no source runtime | — | — | — | — |

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `RelSourcesUpwork` | gated | catalog definition (done) | n/a |
| 2 | other | `sources/` | `MostaqlK.Sources.Mostaql` | added | `sources/MostaqlK.Sources.Upwork/` project + `AddUpworkSource()` | n/a |
| 3 | config | `apps/desktop/MauiProgram.cs` | `AddNafezlySource()` | gated | sibling mount line `AddUpworkSource()` | n/a |
| 4 | other | `capabilities/MostaqlK.Capabilities/Core/Sources/PlatformEnablement.cs` | `IsRolloutEnabled` | gated | rollout AND (done, generic) | n/a |
| 5 | config | `apps/admin/src/MostaqlK.Admin/Persistence/SqliteFeatureFlagRepository.cs` | `ff_targeting_rules` | gated | `AllowWhen` rule row insert | rule edit/remove |
| 6 | api | `apps/admin/src/MostaqlK.Admin/Api/Platform/SourcesApiModule.cs` | `enablement.IsEnabled(descriptor.Id)` | gated | generic (done) | n/a |
| 7 | ui | `capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityEvaluator.cs` | `BuildParityReport` | gated | generic (done) | n/a |
| 8 | test | `docs/feature-flags/README.md` | `rel.sources.upwork.enabled` | gated | Phase 7 matrix | n/a |

## How to close (as executed)

Ships `draft`/`off` — closed by default. Operational close at any time:
remove/disable the targeting rule or set an `ff_overrides` row false;
`PlatformEnablement` re-reads on next evaluation.

## How to reopen (rollout sequence)

1. Land `sources/MostaqlK.Sources.Upwork/` + `AddUpworkSource()` mount.
2. Insert the `AllowWhen(maui_desktop, canary, upwork)` targeting rule via
   `PATCH /api/v1/admin/flags/rel.sources.upwork.enabled` (or seed row).
3. Verify on Desktop-Canary: pipeline seeds `PlatformEnabled=true`, feed
   populates, `/admin/parity` shows Upwork's `/fc` rows including
   `Exclusive` capabilities.
4. Widen: additional rules per platform (Option B mount first), each with
   its own `rolloutPermille` step; `DenyAllRemaining` stays the default.
5. `ff_check.py --drift` after each rule change.

## Data and migrations

Upwork projects land in the same core tables (`projects`, `owners`,
`performers`) keyed by `SourceId upwork`; `InternalIdBand` keeps id
namespacing collision-free. No schema change; OFF drops nothing.

## Verification

- **Prove OFF:** no rule / rule disabled → `IsSourceEnabled(upwork)` false
  → `PlatformEnablement.IsEnabled` false → no pipeline, no API rows.
- **Prove ON (Desktop-Canary):** rule enabled → flag true only for
  `surface=maui_desktop, channel=canary`; other surfaces/channels still
  false (targeting-rule tests, Ring 3).
- **Prove OCP:** `git diff` of the upwork change set touches only
  `sources/MostaqlK.Sources.Upwork/**`, one mount line, and docs — zero
  edits under `packages/`, `runtime/`, `capabilities/` domain code, or
  sibling sources.
- **Invariant tests:** `PlatformEnablement` rollout-AND tests,
  `FeatureFlagGate`/`G1` provider-id scans (Phase 7).

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; records
  the Phase 6 OCP reference walkthrough. `PlatformEnablement` rollout AND
  and the `rel.sources.mostaql`/`nafezly` catalog rows landed in the same
  change so the gate is real, not documented aspiration.

## References

- Base ref (state before the change): `06c6e4e`
- Change ref (commit/PR that closed or gated it): b62b426
- Tickets / PRs / dashboards: [`ff-fc-platform-matrix-plan.md`](../../../ff-fc-platform-matrix-plan.md) §6;
  `docs/decisions/ff-scale-and-fc-matrix-architecture.md`;
  sibling registry rows `rel.sources.mostaql.enabled` /
  `rel.sources.nafezly.enabled` (fully rolled out — registry-only flags)
