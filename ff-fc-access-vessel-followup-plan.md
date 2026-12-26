# Multi-Soul Access Vessel & 6-Layer Scoped Configuration Bounds — Follow-Up Plan (`feat/access-vessel`)

> **Relationship to Plan #1:** Direct architectural follow-up to [`ff-fc-platform-matrix-plan.md`](ff-fc-platform-matrix-plan.md) (implemented on branch `feat/ff-scale-fc-matrix`, HEAD `11c43d6`).
> **Base branch:** Branch `feat/access-vessel` off `feat/ff-scale-fc-matrix` (after any uncommitted edits on `feat/ff-scale-fc-matrix` are committed).
> **Scope:** Cross-surface (`packages/MostaqlK.Types`, `packages/MostaqlK.Foundation`, `capabilities/MostaqlK.Capabilities`, `runtime/MostaqlK.Runtime`, `sources/MostaqlK.Sources.*`, `packages/MostaqlK.Maui.Shared`, `apps/admin`, `apps/desktop`, `apps/mobile`, `apps/telegram`).
> **Status:** Ready for autonomous execution by an implementing agent.
>
> **HARD GATE — READ FIRST:** **Phase 0 (Full Documentation Reading + Comprehensive Specification Authoring) is a mandatory hard gate.** Zero `.cs`, `.csproj`, `.razor`, `.xaml`, or `Directory.Packages.props` files may be created or modified until every document in Step 0.1 has been read in full, every document in Step 0.2 has been authored thoroughly (no thin summaries), and Step 0.3 passes green.

---

## 0. Problem Statement & Audited Gaps (Both Tracks)

### 0.1 Access Vessel Defect on `feat/ff-scale-fc-matrix` ("Body Without a Soul")

The `/ff` scale-tier engine and `/fc` capability engine landed cleanly on `feat/ff-scale-fc-matrix`, **but every call site still collapses to a bare boolean (`PlainBool`)**:

1. `packages/MostaqlK.Foundation/Core/FeatureFlags/IFeatureFlagEvaluator.cs` exposes only `PlainBool IsEnabled(FeatureFlagKey)`. Although `RuntimeFeatureFlagEvaluator.Evaluate(...)` computes a rich `FlagEvaluationResult(Value, Origin, MatchedRuleId)`, `IsEnabled(...)` discards `Origin` and `MatchedRuleId`.
2. Every domain facade (`FeatureFacades.cs`, `FeatureGates.cs`, `MobileFlags.cs`, `TelegramFlags.cs`) returns `PlainBool`, and `FlagsApiModule.cs` (`GET /api/v1/flags/evaluate`) returns only `flags: { key: bool }`.
3. `capabilities/MostaqlK.Capabilities/Core/Capabilities/FeatureAccess.cs` already planted the right seed (`FeatureAvailability` with exhaustive `.Match(available, partial, unavailableBySource, disabledByFlag)`), **but**:
   - It is closed/hardwired to only **two** authorities (`/ff` + `/fc`).
   - It cannot host new orthogonal authorities ("souls") — such as **Monetization / Pricing Plans (Entitlements)**, **Usage Quotas / Metering**, **Security / RBAC / Compliance**, or **Host / Transport Capabilities** — without modifying its core code (violating OCP).
   - It carries **no structured Remediation / UX Intent / Callback** (e.g., `RequiresUpgrade(RequiredPlan, PresentationMode, UpgradeActionKey)` or `QuotaExceeded(Used, Limit, ResetAtUtc, UpgradeActionKey)`).

### 0.2 Audited Configuration & Rate/Transport Bounds Defects (Verified in Live Code)

Live inspection of the repository exposed **five concrete gaps** in how limits and configuration intersect across System, Source, Surface, Channel/Environment, Plan, and User levels:

1. **Unclamped Desktop/Mobile Startup Rate Limiter (`SourcePipelineFactory.cs:81-86`):** `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs` builds `TokenBucketRateLimiter` directly from stored `SettingsKeys.MaxRequestsPerMinute` **without calling `ClampRequestsPerMinute`** — explicitly admitted in `capabilities/MostaqlK.Capabilities/Core/Sources/SourceCadence.cs:23-25`.
2. **Missing Ceilings on Mostaql & `SettingsCatalog`:**
   - `sources/MostaqlK.Sources.Mostaql/MostaqlSource.cs:53` declares `DefaultRequestsPerMinute = 2` but **no `MaxRequestsPerMinute`**, so it silently inherits `int.MaxValue` from `ISourceDescriptor.cs:99`.
   - `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.Builtin.cs:215-223` (`MaxRequestsPerMinute`) and lines `78-87` (`MaxConcurrentDetailFetches`) both set `Min = 1` with **no `Max`** (`Validation = SettingsValidationKind.IntMin`). A Desktop/Mobile user can store `5000` RPM or `100` parallel fetches and the catalog accepts it.
3. **Inverted Hardcoded Cap in Blazor Admin (`28` RPM / `4` Workers):**
   - `apps/admin/src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs:60-65` and `apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:595-602` hardcode `Math.Clamp(..., 1, 28)` and `WorkerCount` in `1..4` inside an isolated `admin.runtime.settings` blob completely outside `SettingsCatalog`.
   - The server host (`Admin`) is artificially frozen at `28`, while client hosts (`Desktop`/`Mobile`) have no upper safety wall at all.
4. **Two-Scope Settings Model vs. Four-Axis `LayerAxis`:**
   - `packages/MostaqlK.Foundation/Core/Sources/SettingsScope.cs` defines only `Global` and `PerSource`.
   - Although `packages/MostaqlK.Foundation/Core/Layers/LayerAxis.cs` and `LayerContext.cs` already define all 4 axes (`Source`, `Channel`, `Surface`, `Environment`), `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.cs:30-83` only resolves `Source` contributions and `OnlyForSurface` visibility — never per-`Surface`, per-`Channel`, per-`Environment`, or per-`Plan` numeric bounds, defaults, or allowed transport tiers.
5. **Host Drift & Zero Clamping Provenance:**
   - Configuration rules are scattered across `AdminRuntimeSettings`, `TelegramOptions`, `SettingsCatalog`, and transport tier restrictions with no single intersection engine.
   - When a user's requested value is clamped (e.g., requesting `20 RPM` on Nafezly which caps at `6 RPM` in `NafezlySource.cs:60-66`), the system emits no typed provenance telling the UI/API **which layer imposed the wall** (remote site safety vs. host/surface cap vs. subscription plan limit).

### 0.3 Unified Architecture: Two Complementary Engines

#### A. Multi-Soul Access Vessel (Fixed-Tier `ladder`, Tiers 10 → 60 + 99)

**Never put pricing plans, quotas, or RBAC rules *inside* `/ff` feature flags.** Each authority ("soul") has a different owner, lifecycle, storage table, and failure UX:

| Tier | Soul (Authority) | Owner & Lifecycle | Question Answered | Denial / Caveat Outcome |
| :--- | :--- | :--- | :--- | :--- |
| **10** | **Ops / Release (`/ff` `FeatureFlagSoul`)** | Engineering — temporary / kill-switch | Is this code safe and live in this surface/channel/env? | `Hidden` (`404` / not rendered — short-circuits immediately; **never** emits a paywall for an OFF flag!) |
| **20** | **Security / Compliance (`SecurityPolicySoul`, RBAC/ABAC)** | Security / Admin — dynamic | Is this actor authorized and compliant to invoke this feature? | `Forbidden(PolicyCode, Remediation)` (`403` — `ContactAdmin` / `VerifyAccount`, **never** emits a paywall!) |
| **30** | **Host / Transport (`HostCapabilitySoul`)** | System — structural per OS/runtime | Does this host/transport support the required runtime capability? | `UnsupportedOnHost(Requirement)` |
| **40** | **Structural Source (`/fc` `SourceCapabilitySoul`)** | Source manifest — immutable per site | Do the selected marketplace(s) structurally support this feature? | `UnavailableBySource(Reason, SuggestedSources)` (short-circuits); or `PassWithCaveat` (`Partial` continues to Tiers 50–60!) |
| **50** | **Commercial Entitlement (`EntitlementPlanSoul`)** | Product / Billing — permanent | Does the account's active subscription plan include this feature? | `RequiresUpgrade(RequiredPlan, PresentationMode, UpgradeActionKey)` (UI renders badge / preview / blur + fires upgrade callback) |
| **60** | **Usage Quota (`UsageQuotaSoul`)** | Product / Billing — periodic | Has the account exhausted its quota for this feature? | `QuotaExceeded(Metric, Used, Limit, ResetAtUtc, UpgradeActionKey)` (`429` / usage meter + upgrade callback) |
| **99** | **Default** | Vessel | All souls passed | `Allowed(AuditTrail)` or `Degraded(Caveats, AuditTrail)` if Tier 40 recorded `Partial` |

#### B. 6-Layer Scoped Configuration & Bounds Envelope (`EffectiveConfigResolver`)

Every bounded setting (e.g., `MaxRequestsPerMinute`, `PollIntervalSeconds`, `MaxConcurrentDetailFetches`, and allowed transport tiers) is resolved by intersecting **six ordered constraint layers** on top of the existing `LayerResolver`:

| Layer | Name | Authority / Source | Example (`MaxRequestsPerMinute` for Mostaql) | Behavior When Active Limit |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **System** | `Foundation` / `Capabilities` global safety guardrail | `1 .. 300` (engine-wide ceiling against runaway bugs) | `ClampedBySafety` (neutral technical hint — never paywall) |
| **2** | **Source (Destination)** | `ISourceDescriptor` remote site tolerance | Mostaql: explicit documented cap · Nafezly: `1 .. 6` · Upwork: `1 .. 6` | `ClampedBySafety` with `Source` limiting layer (never breakable!) |
| **3** | **Surface (App Host)** | `ISurfaceConfigEnvelope` | **Admin:** `1..120` · **Desktop:** `1..24` · **Mobile:** `1..10` · **Telegram:** `0` (does not scrape directly) | `ClampedBySurface` (host capability explanation — never paywall) |
| **4** | **Channel × Environment** | `LayerKey(Channel, Environment)` | `canary` / `dev` / `test` can widen or narrow defaults/bounds without `#if` | `ClampedBySafety` with `ChannelEnvironment` limiting layer |
| **5** | **Plan / Entitlement** | `PlanConfigBoundsContributor` (reads `EntitlementSnapshot`) | `Free`: `1..4` RPM, `>= 60s` poll · `Pro`: up to Surface/Source ceiling | `ClampedByPlan(RequiredPlan, UpgradeActionKey)` (**triggers Upgrade CTA!**) |
| **6** | **User / Operator** | `ISettingsRepository` stored value | User requests `15` RPM | Clamped into `[max(Mins), min(Maxes)]`; returns `EffectiveNumericResolution` |

**Intersection Law:**
- `EffectiveMin = max(all layer Mins)`
- `EffectiveMax = min(all layer Maxes)`
- **Normal case (`EffectiveMin <= EffectiveMax`):** `Effective = Math.Clamp(Requested, EffectiveMin, EffectiveMax)` with exact `LimitingLayer` and `ConfigClampOutcome`.
- **Disjoint-interval case (`EffectiveMin > EffectiveMax`):** **Fail closed safely** — return `ConfigClampOutcome.DisjointFallback` picking the safest non-abusive boundary (highest safety `Min` for intervals like `PollIntervalSeconds`, lowest safety `Max` for rates like `MaxRequestsPerMinute` / `MaxConcurrentDetailFetches`) and emit a diagnostic warning code so no host silently hammers a remote site.

---

## 1. Non-Negotiable Architecture & Skill Compliance

### 1.1 `Dunet` `1.16.2` Placement & 5-Tier Topology Compliance

- **Package:** `Dunet` version **`1.16.2`** (Roslyn Source Generator for zero-overhead, Native AOT-safe Discriminated Unions with compiler-enforced exhaustive `.Match(...)` / `.Switch(...)`).
- **CRITICAL NuGet Pitfall (`Dunet >= 1.11.0`):**
  - **DO NOT** set `PrivateAssets="all"` on `<PackageReference Include="Dunet" />`. Starting in `v1.11.0` through `v1.16.2`, `Dunet` ships the `[Union]` attribute in its runtime assembly; setting `PrivateAssets="all"` hides `[Union]` and fails compilation with `CS0246`.
- **CRITICAL Topology Rule (`TopologyBoundaryGate.cs` Checks 2, 3, 4):**
  - `packages/MostaqlK.Types/MostaqlK.Types.csproj` MUST remain **0 `<PackageReference>`**.
  - `capabilities/MostaqlK.Capabilities/MostaqlK.Capabilities.csproj` MUST remain **0 `<PackageReference>`**.
  - `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj` allows non-forbidden packages (`FoundationForbiddenPackages` bans only SQLite, Dapper, DuckDB, HtmlAgilityPack, Hangfire, Maui, AspNetCore).
  - **Therefore:**
    1. Pin `<PackageVersion Include="Dunet" Version="1.16.2" />` in root `Directory.Packages.props`.
    2. Reference `<PackageReference Include="Dunet" />` **ONLY** in `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj` (without `PrivateAssets="all"`).
    3. Place all domain-neutral `[Union]` types (`AccessVerdict`, `RemediationAction`, `SoulStepOutcome`, `ConfigClampOutcome`) and neutral engines (`Foundation/Core/Access/` and `Foundation/Core/Configuration/`) inside **`packages/MostaqlK.Foundation`**.
    4. `MostaqlK.Capabilities`, `MostaqlK.Runtime`, and `apps/*` consume them transitively while keeping `TopologyBoundaryGate` Checks 2, 3, and 4 100% green.

### 1.2 Foundation Zero-Domain Purity

- `packages/MostaqlK.Foundation/Core/Access/` and `packages/MostaqlK.Foundation/Core/Configuration/` MUST contain **zero** product flag keys, **zero** marketplace names (`Mostaql`, `Nafezly`, `Upwork`), **zero** host-specific magic numbers (`28`, `120`, `24`, `10`, `6`), and **zero** concrete pricing plan names (`Free`, `Pro`, `Enterprise`).
- All product-specific souls, envelopes, bounds, and catalogs live in `MostaqlK.Capabilities`, `sources/*`, `MostaqlK.Runtime`, and `apps/*`.

### 1.3 Formal `ladder` Specifications (Both Engines)

1. **Access Vessel (`AccessPipeline.Evaluate`):**
   - **One-Sentence Guarantee:** *Every feature access decision passes through an ordered, deterministic, zero-I/O fixed-tier ladder of independent souls where higher-precedence operational, security, and structural denials always short-circuit commercial paywalls, and every verdict carries a complete audit trail of which soul decided and why.*
   - **Pure `decide` vs. Thin `interpret`:** Zero I/O, zero `DateTime.Now`, zero exceptions for business denials. Tier 40 `Partial` uses `PassWithCaveat` and **continues** through Tiers 50–60. UI wrappers (`AccessGateView`, `<AccessGate>`, `TelegramAccessRenderer`) and `AccessHttpProblemMapper` perform exhaustive `.Match(...)` interpretation only.
2. **Configuration Bounds Intersection (`EffectiveConfigResolver.Resolve`):**
   - **One-Sentence Guarantee:** *Every bounded runtime setting is computed by intersecting all six ordered constraint layers (`System`, `Source`, `Surface`, `Channel × Env`, `Plan`, `User`) deterministically with zero I/O, returning both the clamped effective value and the exact limiting layer/remediation — failing closed on disjoint intervals.*
   - **Safety Tie-Breaking:** When two layers tie on the exact same `EffectiveMin` or `EffectiveMax` value (e.g., `Source Max = 6` and `Plan Max = 6`), the **higher-safety / lower-rank layer (`System` < `Source` < `Surface` < `ChannelEnvironment` < `Plan`) wins attribution**, so the system **never** shows an upgrade paywall to bypass a wall that upgrading wouldn't actually lift!

### 1.4 `/typing` 3-Tier & `/architecture` Error Contracts

- **Brands:**
  - `packages/MostaqlK.Types/Brands/AccessBrands.cs`: `AccessSoulId`, `FeatureId`, `PlanTierId`, `QuotaMetricId`, `PolicyCode`, `UpgradeActionKey`, `AccessTierRank` + `AccessTierRanks`.
  - `packages/MostaqlK.Types/Brands/ConfigBoundBrands.cs`: `ConfigEnvelopeId`, `BoundReasonCode`, `BoundLimitingLayer` (enum or validated brand: `System`, `Source`, `Surface`, `ChannelEnvironment`, `Plan`, `User`).
- **Error Contract (`Throw` vs `Result` vs Domain Verdict):**
  - **Throw** (startup/wiring defect): duplicate `AccessSoulId`, invalid `AccessTierRank`, null soul/envelope, negative/inverted single-layer bound (`Min > Max` declared inside one layer).
  - **`Result<T, DomainError>`** (I/O / snapshot boundary): `IEntitlementSnapshotSource`, `IQuotaSnapshotSource`, and `IPlanConfigBoundsSource` use `ACC-001..ACC-008`; runtime caches use stale-while-revalidate and never throw on hot paths.
  - **Typed Unions (`AccessVerdict`, `ConfigClampOutcome`)** (normal domain outcomes): never exceptions.
  - **Hot-Path Rule:** Never call external billing APIs (Stripe/Stigg/Lago) synchronously during `Evaluate(...)` or `Resolve(...)`.

---

## 2. Phased Implementation Plan

### Phase 0 — Mandatory Deep Documentation Reading & Comprehensive Specification (STEP 1 — HARD GATE BEFORE CODE)

> **STRICT RULE:** Do NOT touch any `.cs`, `.csproj`, `.xaml`, `.razor`, or `Directory.Packages.props` file during Phase 0. This area touches security, rate-limiting safety, monetization, cross-host settings, and `/ff` + `/fc` invariants — complete, contradiction-free documentation must be written and verified first.

#### Step 0.1 — Mandatory Full Reading List (Read Every File Completely Before Writing)

Read each of these existing docs in full so the new specifications integrate seamlessly with zero drift or contradictions:

- **Core Governance & Context:**
  - `AGENTS.md`
  - `docs/index.md`
  - `docs/steering/index.md`
  - `docs/steering/tech/shared/pipeline-and-concurrency.md`
- **Architecture Pillars:**
  - `docs/architecture/index.md`
  - `docs/architecture/settings-architecture.md`
  - `docs/architecture/error-architecture.md`
  - `docs/architecture/typing-and-contracts.md`
  - `docs/architecture/cross-platform-architecture.md`
  - `docs/architecture/seams-architecture.md`
  - `docs/architecture/gates-architecture.md`
- **Reference, Types, Units & Flags:**
  - `docs/reference/configuration-reference.md`
  - `docs/reference/sync-blocks.md`
  - `docs/TYPES_CATALOG.md`
  - `docs/UNITS.md`
  - `docs/feature-flags/index.md`
- **Contracts (`/contract`):**
  - `docs/contract/index.md`
  - `docs/contract/settings_catalog_authority.md`
  - `docs/contract/settings_container_persistence.md`
  - `docs/contract/feature_flag_gating.md`
  - `docs/contract/capability_parity_orchestration.md`
  - `docs/contract/authority_bus_mutations.md`
- **Decisions & ADRs:**
  - `docs/decisions/index.md`
  - `docs/decisions/repository-topology.md`
  - `docs/decisions/ff-scale-and-fc-matrix-architecture.md`
  - `docs/decisions/adr/core/index.md`
  - `docs/decisions/adr/core/ADR-0004-source-settings-currency-and-secrets.md`
  - `docs/decisions/adr/core/ADR-0005-safe-scheduler-and-rate-policy.md`

#### Step 0.2 — Author Exhaustive, Context-Rich Documentation (No Shallow Summaries)

1. **New Core ADR:** `docs/decisions/adr/core/ADR-0021-multi-soul-access-vessel-and-config-bounds.md`
   - Register in `docs/decisions/adr/core/index.md` and `docs/decisions/index.md`.
   - Explicitly extend `ADR-0005-safe-scheduler-and-rate-policy.md` and `ff-scale-and-fc-matrix-architecture.md`.
   - Must contain: problem statement with exact live-code citations (`SourcePipelineFactory.cs:81-86`, `MostaqlSource.cs:53`, `AdminRuntimeSettings.cs:60-65`, `SourceRuntime.cs:595-602`, `FeatureAccess.cs`), rejected alternatives comparison (`Casbin.NET`, `OpenFGA`, `AWS Cedar`, `Oso`, `Microsoft.FeatureManagement v4`, `OpenFeature`, `NRules`, `RulesEngine`, `OneOf` vs. `Dunet` `1.16.2`), `Dunet` `1.16.2` topology & `PrivateAssets` proof, Mermaid diagrams for **both** the Access Vessel fixed-tier ladder and the 6-Layer Bounds intersection, trade-offs, consequences, and reversal criteria.
2. **New Dedicated Technical Specification:** `docs/architecture/access-and-configuration-bounds.md`
   - Link from `docs/architecture/index.md` and `docs/index.md`.
   - Must thoroughly specify:
     - Every soul (`FeatureFlagSoul`, `SecurityPolicySoul`, `HostCapabilitySoul`, `SourceCapabilitySoul`, `EntitlementPlanSoul`, `UsageQuotaSoul`), its exact tier rank, owner, lifecycle, storage authority, and denial semantics.
     - Complete `AccessVerdict` & `RemediationAction` shapes, `UpgradePresentationMode` matrix (`LockedBadge`, `InteractivePreview`, `BlurredOverlay`, `HardRedirect`), HTTP status/RFC 9457 mapping table, and UI/Telegram interpretation rules.
     - All **6 configuration bound layers** (`System`, `Source`, `Surface`, `Channel × Environment`, `Plan`, `User`), exact mathematical intersection formulas (`EffectiveMin = max(Mins)`, `EffectiveMax = min(Maxes)`), safety tie-breaking law, and disjoint-interval fail-closed semantics.
     - **Concrete worked matrix tables** covering `Admin` × `Desktop` × `Mobile` × `Telegram` across `Mostaql` × `Nafezly` × `Upwork` and `Free` × `Pro` × `Enterprise` for `MaxRequestsPerMinute`, `PollIntervalSeconds`, `MaxConcurrentDetailFetches`, and allowed transport tiers.
     - Explicit anti-patterns (e.g., showing a paywall for an OFF flag, showing an upgrade CTA when a Source/Surface ceiling ties with a Plan ceiling, storing pricing tiers inside `/ff`, calling billing APIs synchronously in hot paths, setting `PrivateAssets="all"` on `Dunet` `1.16.2`).
3. **Two New Ownership Contracts (`/contract` single-responsibility law) + register in `docs/contract/index.md`:**
   - `docs/contract/access_decision_vessel.md` — `OoU` ownership across Storage, Foundation, Capabilities, Runtime, and App Hosts.
   - `docs/contract/scoped_configuration_bounds.md` — `OoU` ownership of bound declarations, intersection resolution, clamping provenance, and enforcement at pipeline startup/live-reconfigure.
4. **Full Reconciliation Updates to Existing Docs (`/conform` zero-contradiction standard):**
   - `docs/architecture/settings-architecture.md`: retire the stale Wave-2 Host-Surface Filtering Gap note, document the 6-layer bounds model, `ISurfaceConfigEnvelope`, and `EffectiveConfigResolver`.
   - `docs/reference/configuration-reference.md`: document Surface/Source/Plan effective bounds & clamping provenance rules while preserving exact 1:1 `SettingsCatalog` mirror parity (`TestConfigurationReferenceMatchesCatalog`).
   - `docs/steering/tech/shared/pipeline-and-concurrency.md`: document unified startup & runtime clamping across Desktop, Mobile, and Admin (retiring the discrepancy where Admin capped at `28` while Desktop/Mobile didn't clamp).
   - `docs/feature-flags/index.md`: explicitly state that `/ff` is Tier 10 (`FeatureFlagSoul`) inside the unified Access Vessel and MUST NOT store pricing plans or RBAC permissions.
   - `docs/TYPES_CATALOG.md`, `docs/UNITS.md` (`docs/units/shared.md`, `docs/units/maui.md`, `docs/units/admin.md`), and `docs/reference/sync-blocks.md`.

#### Step 0.3 — Phase 0 Verification Gate (Must Pass Before Phase 1)

- Verify every new/modified markdown link resolves cleanly on disk (no broken relative links).
- Run `dotnet run --project apps/admin/tools/ParserTests/ParserTests.csproj` (confirming `TestConfigurationReferenceMatchesCatalog` and doc checks remain green).
- Confirm zero contradictions between `ADR-0021`, `ADR-0005`, `settings-architecture.md`, `configuration-reference.md`, `pipeline-and-concurrency.md`, and the two new contracts.

---

### Phase 1 — `/typing` Brands, `Dunet` `1.16.2`, `Foundation` Neutral Access Vessel & Bounds Engine (`packages/`)

#### 1.1 Package & Public API Wiring
- Edit `Directory.Packages.props`: add `<PackageVersion Include="Dunet" Version="1.16.2" />`.
- Edit `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj`: add `<PackageReference Include="Dunet" />` (**NO** `PrivateAssets="all"`).
- Update `packages/MostaqlK.Types/PublicAPI.Unshipped.txt` and `packages/MostaqlK.Foundation/PublicAPI.Unshipped.txt` with every new public symbol.

#### 1.2 Expose Provenance on `IFeatureFlagEvaluator`
- Edit `packages/MostaqlK.Foundation/Core/FeatureFlags/IFeatureFlagEvaluator.cs`: add `public FlagEvaluationResult Evaluate(FeatureFlagKey flagKey);` (keep `IsEnabled(flagKey)` delegating to `Evaluate(flagKey).Value`).
- Verify `RuntimeFeatureFlagEvaluator` (already implements `Evaluate`) and update test fakes across `MostaqlK.Engine.Tests`, `MostaqlK.Admin.Tests`, and `MostaqlK.Telegram.Tests`.

#### 1.3 New `/typing` Brands
- **`packages/MostaqlK.Types/Brands/AccessBrands.cs`:** `AccessSoulId`, `FeatureId`, `PlanTierId`, `QuotaMetricId`, `PolicyCode`, `UpgradeActionKey`, `AccessTierRank`, `AccessTierRanks`.
- **`packages/MostaqlK.Types/Brands/ConfigBoundBrands.cs`:** `ConfigEnvelopeId`, `BoundReasonCode`, `BoundLimitingLayer` (`System`, `Source`, `Surface`, `ChannelEnvironment`, `Plan`, `User`).

#### 1.4 Neutral Access Vessel (`packages/MostaqlK.Foundation/Core/Access/`)
- `UpgradePresentationMode.cs` (`LockedBadge`, `InteractivePreview`, `BlurredOverlay`, `HardRedirect`).
- `RemediationAction.cs` (`[Union]` via `Dunet`: `None`, `TriggerUpgrade`, `ShowQuotaUpgrade`, `SuggestSources`, `ContactAdmin`, `VerifyAccount`).
- `AccessVerdict.cs` (`[Union]` via `Dunet`: `Allowed`, `Degraded`, `RequiresUpgrade`, `QuotaExceeded`, `UnavailableBySource`, `UnsupportedOnHost`, `Forbidden`, `Hidden`) + `IsUsable`, `ToRemediation()`, `GetTrail()`.
- `AccessAuditTrail.cs` (`AccessSoulTrace`, `AccessAuditTrail`, `AccessCaveat`).
- `AccessContext.cs`, `IAccessSoul.cs`, `SoulStepOutcome.cs` (`[Union]` via `Dunet`: `Pass`, `PassWithCaveat`, `Decide`).
- `AccessPipeline.cs` & `AccessPipelineBuilder.cs` (fluent registration, startup validation, stable sort by `(TierRank, RegistrationOrder)`).
- Ports & Errors: `EntitlementSnapshot.cs`, `QuotaSnapshot.cs`, `IEntitlementSnapshotSource.cs`, `IQuotaSnapshotSource.cs`, `AccessErrors.cs` (`ACC-001..ACC-008`).

#### 1.5 Neutral 6-Layer Bounds Engine (`packages/MostaqlK.Foundation/Core/Configuration/`)
- `NumericBound.cs` (`int? Min`, `int? Max`, `int? Default`, validated so single-layer `Min <= Max`).
- `ConfigBoundConstraint.cs` (`BoundLimitingLayer Layer`, `SettingKey Key`, `NumericBound Bound`, `BoundReasonCode ReasonCode`, `PlanTierId? RequiredPlan = null`, `UpgradeActionKey? UpgradeActionKey = null`, `NonEmptyString? Message = null`).
- `ConfigClampOutcome.cs` (`[Union]` via `Dunet`):
  - `Unclamped`
  - `ClampedBySafety(BoundLimitingLayer Layer, BoundReasonCode ReasonCode, NonEmptyString? Message)`
  - `ClampedBySurface(ConfigEnvelopeId EnvelopeId, BoundReasonCode ReasonCode, NonEmptyString? Message)`
  - `ClampedByPlan(PlanTierId RequiredPlan, UpgradeActionKey UpgradeActionKey, NonEmptyString? Message)`
  - `DisjointFallback(BoundLimitingLayer MinOwner, BoundLimitingLayer MaxOwner, BoundReasonCode ReasonCode)`
- `EffectiveNumericResolution.cs` (`SettingKey Key`, `int Requested`, `int Effective`, `int? EffectiveMin`, `int? EffectiveMax`, `BoundLimitingLayer LimitingLayer`, `ConfigClampOutcome Outcome`, `IReadOnlyList<ConfigBoundConstraint> EvaluatedConstraints`).
- `ISurfaceConfigEnvelope.cs` (`ConfigEnvelopeId Id`, `FeatureSurface Surface`, `IReadOnlyList<ConfigBoundConstraint> Bounds`, `IReadOnlySet<NonEmptyString> AllowedTransportTiers`).
- `IConfigBoundsContributor.cs` (OCP seam for `Source`, `ChannelEnvironment`, `Plan`, or future host/compliance layers).
- `EffectiveConfigResolver.cs` (pure zero-I/O intersection engine implementing `EffectiveMin = max(Mins)`, `EffectiveMax = min(Maxes)`, safety-first tie-breaking, and disjoint-interval fail-closed policy).

---

### Phase 2 — Concrete Souls, Surface Envelopes, Startup Clamp Fix & Runtime Cache (`capabilities/`, `sources/`, `runtime/`)

#### 2.1 Six Pure Access Souls (`capabilities/MostaqlK.Capabilities/Core/Access/`)
1. `FeatureFlagSoul` (`ops.ff`, Tier 10) — calls `IFeatureFlagEvaluator.Evaluate(...)`; OFF → `Hidden`.
2. `SecurityPolicySoul` (`sec.rbac`, Tier 20) — scopes/account checks; deny → `Forbidden`.
3. `HostCapabilitySoul` (`host.cap`, Tier 30) — OS/transport requirements; lack → `UnsupportedOnHost`.
4. `SourceCapabilitySoul` (`cap.fc`, Tier 40) — `Unavailable` → `UnavailableBySource(SuggestedSources)`; `Partial` → `PassWithCaveat` (continues to Tiers 50–60!).
5. `EntitlementPlanSoul` (`ent.plan`, Tier 50) — commercial gate; unentitled or missing snapshot on commercialized feature → `RequiresUpgrade`.
6. `UsageQuotaSoul` (`ent.quota`, Tier 60) — metered counter check; exhausted → `QuotaExceeded`.

#### 2.2 Explicit Source Ceilings & Concrete Surface Envelopes
- **Edit `sources/MostaqlK.Sources.Mostaql/MostaqlSource.cs`:** Declare explicit documented `MaxRequestsPerMinute` (retiring silent `int.MaxValue` inheritance). Keep `NafezlySource.cs` (`6` RPM / `60s`) and `UpworkSource.cs` (`6` RPM / `60s`) aligned with `ISourceDescriptor`.
- **Add Surface Envelopes** (`capabilities/MostaqlK.Capabilities/Core/Configuration/` or owning host projects):
  - `DesktopConfigEnvelope` (conservative client bounds, e.g., `MaxRequestsPerMinute` `1..24`, `MaxConcurrentDetailFetches` `1..4`, desktop transport tiers).
  - `MobileConfigEnvelope` (battery/OS bounds, e.g., `MaxRequestsPerMinute` `1..10`, `MaxConcurrentDetailFetches` `1..2`, mobile transport tiers).
  - `AdminConfigEnvelope` (server ingestion bounds replacing hardcoded `28`, e.g., `MaxRequestsPerMinute` `1..120`, `WorkerCount` `1..8`, server transport tiers — still strictly capped by each `ISourceDescriptor.MaxRequestsPerMinute`, so Nafezly stays `<= 6`!).
  - `TelegramConfigEnvelope` (no direct scraping: `MaxRequestsPerMinute = 0..0`, consumes Admin Platform API v1 only).
- **Add `PlanConfigBoundsContributor`:** Maps `EntitlementSnapshot.ConfigBounds` into `BoundLimitingLayer.Plan` constraints with `RequiredPlan` + `UpgradeActionKey`.

#### 2.3 Fix `SourcePipelineFactory.cs` & Upgrade `SettingsCatalog`
- **Fix `runtime/MostaqlK.Runtime/Services/Pipeline/SourcePipelineFactory.cs:81-86`:**
  - Resolve `MaxRequestsPerMinute`, `PollIntervalSeconds`, and `MaxConcurrentDetailFetches` through `EffectiveConfigResolver.Resolve(...)` at startup and on live settings apply — **eliminating the unclamped limiter bug permanently**.
- **Upgrade `runtime/MostaqlK.Runtime/Features/Settings/SettingsCatalog.cs` & `SettingsCatalog.Builtin.cs`:**
  - Fold `LayerAxis.Source`, `LayerAxis.Surface`, `LayerAxis.Channel`, and `LayerAxis.Environment` bounds/defaults via `LayerResolver` + `EffectiveConfigResolver`.
  - Provide explicit system safety bounds on `MaxRequestsPerMinute` and `MaxConcurrentDetailFetches` so no host can accept unbounded values.
  - Keep `TestConfigurationReferenceMatchesCatalog` 1:1 mirror parity intact.

#### 2.4 Evolve `FeatureAccess.cs`, Facades & Runtime Snapshot Cache
- Evolve `capabilities/MostaqlK.Capabilities/Core/Capabilities/FeatureAccess.cs`: add `Evaluate(AccessPipeline, AccessContext)` while keeping legacy `Check(...)` overloads delegating internally.
- Evolve `FeatureFacades.cs`, `MobileFlags.cs`, `TelegramFlags.cs`: keep pure kill-switches as `PlainBool`, add `AccessVerdict`-returning methods for gated user-facing features.
- Add `runtime/MostaqlK.Runtime/Features/Access/LocalEntitlementSnapshotCache.cs` (mirrors `LocalFlagSnapshotCache.cs`): atomic temp+replace cache per channel (`%LocalAppData%\MostaqlK[.Canary]\`), lock-free `CurrentEntitlements`, `CurrentQuotas`, and `CurrentPlanBounds`, publishing `AccessSnapshotUpdated` on `IAuthorityBus`.

---

### Phase 3 — 3NF Entitlements & Plan Bounds Store, Admin Hardcode Removal & Platform API v1 (`apps/admin`)

#### 3.1 3NF SQLite Schema (`apps/admin/src/MostaqlK.Admin/Persistence/AdminEntitlementSchemaModule.cs`)
Register a new `IAdminSchemaModule` with **7 normalized 3NF tables**:
1. `billing_plans` (`plan_id PK`, `display_name`, `rank UNIQUE`, `is_active`, `row_version`, `updated_at_utc`) — seeded `free` (0), `pro` (10), `enterprise` (20).
2. `plan_feature_entitlements` (`plan_id FK`, `feature_id`, `is_included`, `presentation_mode CHECK(...)`, `upgrade_action_key`, `upgrade_message NULL`, `PRIMARY KEY (plan_id, feature_id)`).
3. `plan_quota_limits` (`plan_id FK`, `metric_id`, `max_limit CHECK(>=0)`, `window_kind CHECK(...)`, `upgrade_action_key`, `PRIMARY KEY (plan_id, metric_id)`).
4. `plan_config_bounds` (`plan_id FK`, `setting_key`, `surface NULL`, `source_id NULL`, `min_value NULL`, `max_value NULL`, `upgrade_action_key`, `upgrade_message NULL`, `CHECK (min_value IS NULL OR max_value IS NULL OR min_value <= max_value)`).
5. `subject_subscriptions` (`subject_id PK`, `plan_id FK`, `status CHECK(...)`, `expires_at_utc NULL`, `external_provider NULL`, `external_ref NULL`, `row_version`, `updated_at_utc`).
6. `subject_quota_usage` (`subject_id`, `metric_id`, `window_key`, `used_count CHECK(>=0)`, `reset_at_utc NULL`, `updated_at_utc`, `PRIMARY KEY (subject_id, metric_id, window_key)`).
7. `upgrade_callback_intents` (`intent_id PK`, `subject_id`, `feature_id`, `required_plan_id FK`, `action_key`, `surface`, `deciding_soul`, `created_at_utc`).

#### 3.2 Remove Hardcoded `28` RPM / `4` Workers in Admin
- **Edit `apps/admin/src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs` & `apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs:595-602`:**
  - Remove hardcoded `Math.Clamp(..., 1, 28)` and `1..4` worker bounds.
  - Validate and clamp through `AdminConfigEnvelope` + `EffectiveConfigResolver` (so Admin honors `ISourceDescriptor` ceilings like Nafezly `6` RPM and can raise Mostaql safely up to the surface/source intersection!).

#### 3.3 Repository, Platform API v1 & Problem Mapper
- Create `SqliteEntitlementRepository.cs` implementing `IEntitlementSnapshotSource`, `IQuotaSnapshotSource`, and `If-Match` / `row_version` admin CRUD.
- Add route constants to `V1ApiRoutes.cs`: `AccessEvaluate = "/access/evaluate"`, `AccessUpgradeIntents = "/access/upgrade-intents"`, `AdminPlans = "/plans"`, `AdminPlanById = "/plans/{planId}"`, `AdminPlanBounds = "/plans/{planId}/bounds"`, `AdminSubjectSubscription = "/subjects/{subjectId}/subscription"`.
- Create `AccessApiModule.cs` (`IPlatformApiModule`):
  - `GET /api/v1/access/evaluate` (zero-leak: omits `Hidden` features, returns `ETag`/`304`, includes resolved numeric bounds & limiting layer when requested).
  - `POST /api/v1/access/upgrade-intents` (`Idempotency-Key` + `BoundedBodyReader` guarded).
  - Admin routes (`MapAdminEndpoints`, Administrator policy, `If-Match` `412`, `Idempotency-Key`, `IAdminAuditService`, publishes `SubjectSubscriptionChanged` on `IAuthorityBus`).
- Create `AccessHttpProblemMapper.cs`: `Hidden`→`404`, `Forbidden`→`403`, `RequiresUpgrade`→`402` (RFC 9457 extension), `QuotaExceeded`→`429` (`Retry-After`), `UnavailableBySource`→`422`, `UnsupportedOnHost`→`501`.

> **Future Extension Seam (Not Installed in This Pass):** If Admin later needs non-deployed JSON promotional/cohort rules, plug a `RulesEngine` adapter inside `apps/admin` behind `IEntitlementSnapshotSource` — zero changes to `Foundation`, `Capabilities`, or mobile/desktop clients.

---

### Phase 4 — Cross-Surface UI Gate Wrappers, Clamping Provenance UI & Callbacks

1. **Shared MAUI (`packages/MostaqlK.Maui.Shared/Access/`):**
   - `IAccessUpgradeHandler` (`HandleUpgradeAsync`, `HandleQuotaAsync`, `HandleBoundUpgradeAsync`).
   - `AccessGateView` exhaustively matching `AccessVerdict` (`Allowed`, `Degraded`, `RequiresUpgrade` across all 4 `UpgradePresentationMode`s, `QuotaExceeded`, `UnavailableBySource`, `UnsupportedOnHost`, `Forbidden`, `Hidden`).
   - Settings UI clamping provenance badges driven by `EffectiveNumericResolution`:
     - `ClampedBySafety` / `ClampedBySurface` → neutral explanatory hint (*"Limited by Nafezly safety limit: 6/min"* or *"Limited by Mobile host limit: 10/min"*) — **NO paywall!**
     - `ClampedByPlan` → badge + inline Upgrade CTA firing `IAccessUpgradeHandler`.
   - Mobile `Plugin.Maui.BottomSheet` paywall sheet + Desktop modal dialog.
2. **Telegram Bot (`apps/telegram/Access/TelegramAccessRenderer.cs`):**
   - Exhaustive `verdict.Match(...)`: `Hidden` stays silent/unknown; `RequiresUpgrade` / `QuotaExceeded` send concise localized message + inline button wired to `POST /api/v1/access/upgrade-intents`; `UnavailableBySource` offers suggested source toggle.
3. **Admin Blazor (`apps/admin`):**
   - `<AccessGate Verdict="..." OnUpgrade="...">` component.
   - Plans, Feature Entitlements, Quota Limits, Plan Config Bounds, and Subject Subscriptions editor with **live preview** showing both the evaluated `AccessAuditTrail` and the 6-layer `EffectiveNumericResolution` breakdown for any `(Surface, Source, Channel, Plan, Requested)` tuple!

---

### Phase 5 — Automated Gates, Golden Matrices & End-to-End Tests

1. **New Static Gate (`apps/admin/tools/ParserTests/AccessVesselGate.cs`):**
   - Register in `apps/admin/tools/ParserTests/Program.cs`.
   - Enforces:
     1. `Dunet` `<PackageReference>` appears **only** in `packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj` (never `Types` or `Capabilities`).
     2. `Foundation/Core/Access/` and `Foundation/Core/Configuration/` pass zero-domain purity (no flag, source, plan, or hardcoded host limit literals).
     3. No raw inline plan-name branching (`== "pro"`, `== "free"`, `== "enterprise"`) outside `EntitlementPlanSoul` and seed/test files.
     4. Every `IAccessSoul` implementation has a unique `AccessSoulId` and valid `AccessTierRank`.
     5. No hardcoded `Math.Clamp(..., 1, 28)` in `SourceRuntime.cs` / `AdminRuntimeSettings.cs`, and `SourcePipelineFactory.cs` routes limiter/poll/concurrency through `EffectiveConfigResolver`.
2. **Access Vessel Golden Precedence Matrix (`apps/admin/tests/MostaqlK.Engine.Tests/AccessPipelineTests.cs`):**
   - `Ops OFF` + `Plan Free` → **`Hidden`** (never `RequiresUpgrade`).
   - `Ops ON` + `RBAC Deny` + `Plan Free` → **`Forbidden`** (never `RequiresUpgrade`).
   - `Ops ON` + `FC Unavailable` + `Plan Free` → **`UnavailableBySource`** (never `RequiresUpgrade`).
   - `Ops ON` + `FC Partial` + `Plan Free` → **`RequiresUpgrade`** (commercial gate still applies!).
   - `Ops ON` + `FC Partial` + `Plan Pro` + `Quota OK` → **`Degraded`** (caveat preserved!).
   - `Ops ON` + `FC Full` + `Plan Pro` + `Quota Exceeded` → **`QuotaExceeded`**.
   - `Ops ON` + `FC Full` + `Plan Pro` + `Quota OK` → **`Allowed`**.
   - **OCP Test:** Add test-only 7th soul (`ComplianceGeoSoul`, Tier 25) via `AccessPipelineBuilder.AddSoul(...)` without editing any production class.
3. **6-Layer Bounds Intersection Golden Matrix (`apps/admin/tests/MostaqlK.Engine.Tests/EffectiveConfigResolverTests.cs`):**
   - `Admin` (`120` RPM) × `Nafezly` (`6` RPM) × `Requested = 50` → **`Effective = 6`, `ClampedBySafety` (`Source`)**.
   - `Mobile` (`10` RPM) × `Mostaql` (`60` RPM) × `Requested = 30` → **`Effective = 10`, `ClampedBySurface` (`Mobile`)**.
   - `Desktop` (`24` RPM) × tampered stored `5000` RPM in `SourcePipelineFactory` → **`Effective = 24`, `ClampedBySurface`**.
   - `Desktop` (`24` RPM) × `Mostaql` (`60` RPM) × `Plan Free` (`4` RPM) × `Requested = 15` → **`Effective = 4`, `ClampedByPlan` (`pro`, `UpgradeActionKey`)**.
   - **Tie-Break Safety Test:** `Source Max = 6` and `Plan Max = 6` → **`ClampedBySafety` (`Source`)**, NEVER `ClampedByPlan` (never sell an upgrade that cannot lift the cap!).
   - **Disjoint Interval Test:** `Min = 20` vs `Max = 6` → **`DisjointFallback`**, fails closed to safest bound.
4. **Contract-Verified Fakes & Hostile API / Surface Tests:**
   - Shared contract suite for in-memory fake + `SqliteEntitlementRepository`.
   - `AccessApiTests.cs` (`MostaqlK.Admin.Tests`): zero-leak `Hidden` omission, `ETag`/`304`, idempotency replay + `409` mismatch + `413` body cap, `If-Match` `412`, audit log entries.
   - `TelegramAccessRendererTests` (`MostaqlK.Telegram.Tests`) and headless `AccessGateBehaviorTests` (`MostaqlK.Engine.Tests`).

---

### Phase 6 — Changelogs, Sync Blocks & Verification

1. Update `apps/admin/CHANGELOG.md`, `apps/desktop/CHANGELOG.md`, `apps/mobile/CHANGELOG.md`, `apps/telegram/CHANGELOG.md`, and `docs/reference/sync-blocks.md`.
2. Run verification commands (all must exit `0`):
   - `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick`
   - `dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj`
   - `dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj`
   - `dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj`
   - `dotnet run --project apps/admin/tools/ParserTests/ParserTests.csproj`

---

## 3. Pitfalls & Guardrails for the Executing Agent

1. **Phase 0 is a hard gate** — read every file in Step 0.1 and finish + verify all Step 0.2 docs before writing any code.
2. **Do NOT add `PrivateAssets="all"` to `Dunet` `1.16.2`** — it hides `[Union]` and breaks compilation with `CS0246`.
3. **Do NOT reference `Dunet` in `MostaqlK.Types` or `MostaqlK.Capabilities`** — `TopologyBoundaryGate` enforces 0 `PackageReference`s in both.
4. **Keep `PublicAPI.Unshipped.txt` in sync** for `MostaqlK.Types` and `MostaqlK.Foundation` (`RS0016`).
5. **Zero synchronous I/O inside `IAccessSoul.Evaluate(...)` or `EffectiveConfigResolver.Resolve(...)`** — both run purely against lock-free snapshots.
6. **Respect `[ErrorOutcome]` annotations** in `apps/admin` and `apps/telegram` so `ErrorHandlingAudit` stays within baseline.
7. **Never emit a paywall or upgrade CTA** for `Hidden`, `Forbidden`, `ClampedBySafety` (`System`/`Source`/`ChannelEnvironment`), or `ClampedBySurface` — and always apply safety-first tie-breaking when two limits are equal.
