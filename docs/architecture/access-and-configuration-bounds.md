# Access Vessel & Scoped Configuration Bounds — Technical Specification

> Binding spec for ADR-0021. Two domain-pure engines in
> `packages/MostaqlK.Foundation`: the **Access Vessel** (ordered authority
> souls → typed verdict) and **Scoped Configuration Bounds** (six-layer
> intersection → clamped value + provenance). Contracts:
> [`../contract/access_decision_vessel.md`](../contract/access_decision_vessel.md),
> [`../contract/scoped_configuration_bounds.md`](../contract/scoped_configuration_bounds.md).
> Enforced by `AccessVesselGate` (ParserTests) + golden matrices.

---

## 1. Access Vessel

### 1.1 Guarantees

- **One-sentence guarantee:** every gated access decision passes through an
  ordered, deterministic, zero-I/O fixed-tier ladder of independent souls
  where higher-precedence operational, security, and structural denials
  always short-circuit commercial paywalls, and every verdict carries a
  complete audit trail of which soul decided and why.
- **Pure `decide` vs thin `interpret`:** souls and `AccessPipeline.Evaluate`
  perform zero I/O, zero `DateTime.Now`, zero exceptions for business
  denials. UI wrappers (`AccessGateView`, `<AccessGate>`,
  `TelegramAccessRenderer`) and `AccessHttpProblemMapper` do exhaustive
  `.Match(...)` interpretation only.
- **Hot-path rule:** never call billing/quota APIs synchronously inside
  `Evaluate`; souls read lock-free snapshots only.

### 1.2 Souls (fixed tiers)

| Tier | Soul | `AccessSoulId` | Owner/lifecycle | Question | Denial outcome |
|---|---|---|---|---|---|
| 10 | `FeatureFlagSoul` | `ops.ff` | Engineering — temporary/kill-switch | Is this code live for this surface/channel/env? | `Hidden` — 404/not rendered; **never** a paywall |
| 20 | `SecurityPolicySoul` | `sec.rbac` | Security/Admin — dynamic | Is this actor authorized & compliant? | `Forbidden(PolicyCode, Remediation)` — `ContactAdmin`/`VerifyAccount`, never paywall |
| 30 | `HostCapabilitySoul` | `host.cap` | System — structural per OS/runtime | Does this host/transport support the requirement? | `UnsupportedOnHost(Requirement)` |
| 40 | `SourceCapabilitySoul` | `cap.fc` | Source manifest — immutable per site | Do selected marketplaces structurally support this? | `Unavailable` → `UnavailableBySource(Reason, SuggestedSources)` (short-circuit); `Partial` → `PassWithCaveat` (**continues** to 50–60) |
| 50 | `EntitlementPlanSoul` | `ent.plan` | Product/Billing — permanent | Does the account's plan include this? | `RequiresUpgrade(RequiredPlan, PresentationMode, UpgradeActionKey)` |
| 60 | `UsageQuotaSoul` | `ent.quota` | Product/Billing — periodic | Is the account's quota exhausted? | `QuotaExceeded(Metric, Used, Limit, ResetAtUtc, UpgradeActionKey)` |
| 99 | — | — | Vessel | All souls passed | `Allowed(AuditTrail)` or `Degraded(Caveats, AuditTrail)` when Tier-40 caveats exist |

### 1.3 Types (`/typing` Tier-2 brands, `Types/Brands/AccessBrands.cs`)

`AccessSoulId`, `FeatureId`, `PlanTierId`, `QuotaMetricId`, `PolicyCode`,
`UpgradeActionKey`, `AccessTierRank`, `AccessTierRanks`.

### 1.4 Verdict & remediation unions (Dunet `[Union]`, Foundation only)

`AccessVerdict`: `Allowed(AuditTrail)` · `Degraded(Caveats, AuditTrail)` ·
`RequiresUpgrade(RequiredPlan, PresentationMode, UpgradeActionKey, Message?)` ·
`QuotaExceeded(Metric, Used, Limit, ResetAtUtc, UpgradeActionKey)` ·
`UnavailableBySource(Reason, SuggestedSources)` ·
`UnsupportedOnHost(Requirement)` ·
`Forbidden(PolicyCode, Remediation)` · `Hidden`.
Members: `IsUsable` (Allowed|Degraded), `ToRemediation()`, `GetTrail()`.

`RemediationAction`: `None` · `TriggerUpgrade` · `ShowQuotaUpgrade` ·
`SuggestSources` · `ContactAdmin` · `VerifyAccount`.

`SoulStepOutcome`: `Pass` · `PassWithCaveat(caveat)` · `Decide(verdict)`.

`UpgradePresentationMode`: `LockedBadge` · `InteractivePreview` ·
`BlurredOverlay` · `HardRedirect`.

### 1.5 Ports & snapshots

- `IAccessSoul { AccessSoulId Id; AccessTierRank Tier; SoulStepOutcome
  Evaluate(AccessContext ctx); }` — pure, synchronous, no I/O.
- `EntitlementSnapshot` / `QuotaSnapshot` — immutable records consumed by
  souls; produced by `IEntitlementSnapshotSource` /
  `IQuotaSnapshotSource` returning `Result<T, DomainError>` with
  **ACC-001..008** (snapshot unavailable, corrupt, plan unknown, quota
  window invalid, subject unknown, provider unreachable, stale-beyond-grace,
  internal).
- `AccessContext` — `FeatureId`, `FeatureSurface`, `ReleaseChannel`,
  `EnvironmentMode`, `SourceId?`, `SubjectId?`, `ActorRoles`,
  `EntitlementSnapshot?`, `QuotaSnapshot?`.
- `AccessAuditTrail` / `AccessSoulTrace` / `AccessCaveat` — ordered soul
  traces (id, tier, outcome) + caveats for `Degraded`.

### 1.6 Pipeline

`AccessPipelineBuilder.AddSoul(soul)` (fluent, startup-validated:
duplicate `AccessSoulId` or `AccessTierRank` → **Throw**; null soul/envelope
→ Throw). `AccessPipeline.Evaluate(ctx)` sorts by `(TierRank,
RegistrationOrder)`, runs souls until first `Decide` or collects
`PassWithCaveat`s to Tier 99. `AccessPipeline` is registered once per
composition root (each app host).

### 1.7 HTTP mapping (`AccessHttpProblemMapper`, RFC 9457)

| Verdict | HTTP | Notes |
|---|---|---|
| `Hidden` | 404 | byte-identical to unknown route; never enumerated |
| `Forbidden` | 403 | `policyCode` + remediation in problem extensions |
| `RequiresUpgrade` | 402 | RFC 9457 extension members: `requiredPlan`, `presentationMode`, `upgradeActionKey` |
| `QuotaExceeded` | 429 | `Retry-After` from `ResetAtUtc` |
| `UnavailableBySource` | 422 | `suggestedSources` extension |
| `UnsupportedOnHost` | 501 | `requirement` extension |
| `Allowed`/`Degraded` | 200 | `Degraded` adds `caveats` extension |

`GET /api/v1/access/evaluate` omits `Hidden` features entirely (zero-leak),
returns `ETag`/`304`, `Cache-Control: private`, `Vary: Authorization`.
`POST /api/v1/access/upgrade-intents` is `Idempotency-Key` +
`BoundedBodyReader` guarded.

---

## 2. Scoped Configuration Bounds

### 2.1 Guarantee

Every bounded runtime setting is computed by intersecting all six ordered
constraint layers deterministically with zero I/O, returning both the
clamped effective value and the exact limiting layer/remediation — failing
closed on disjoint intervals.

### 2.2 Layers & intersection law

| # | Layer (`BoundLimitingLayer`) | Authority | Example (`MaxRequestsPerMinute`, Mostaql) |
|---|---|---|---|
| 1 | `System` | Foundation/Capabilities global safety guardrail | `1..300` |
| 2 | `Source` | `ISourceDescriptor` remote tolerance | Mostaql explicit cap · Nafezly `1..6` · Upwork `1..6` |
| 3 | `Surface` | `ISurfaceConfigEnvelope` per host | Admin `1..120` · Desktop `1..24` · Mobile `1..10` · Telegram `0` |
| 4 | `ChannelEnvironment` | `LayerKey(Channel, Environment)` | canary/dev/test widen or narrow |
| 5 | `Plan` | `PlanConfigBoundsContributor` (reads `EntitlementSnapshot.ConfigBounds`) | Free `1..4`, Pro up to surface/source ceiling |
| 6 | `User` | `ISettingsRepository` stored value | user requests `15` |

**Law:** `EffectiveMin = max(all Mins)`; `EffectiveMax = min(all Maxes)`.
`EffectiveMin <= EffectiveMax` → `Clamp(Requested, EffectiveMin,
EffectiveMax)` with `LimitingLayer` + `ConfigClampOutcome`.
`EffectiveMin > EffectiveMax` → `DisjointFallback`: pick the safest
non-abusive boundary — **highest safety `Min` for interval settings**
(e.g. `PollIntervalSeconds`), **lowest safety `Max` for rate/concurrency
settings** (e.g. `MaxRequestsPerMinute`, `MaxConcurrentDetailFetches`) —
and emit a diagnostic warning; no host silently hammers a remote site.

**Tie-break:** equal `EffectiveMin`/`EffectiveMax` from two layers → the
higher-safety/lower-rank layer wins attribution
(`System` < `Source` < `Surface` < `ChannelEnvironment` < `Plan`), so a
`ClampedByPlan` upgrade CTA is never shown when upgrading cannot lift the
wall.

### 2.3 Types (`/typing` Tier-2 brands, `Types/Brands/ConfigBoundBrands.cs`)

`ConfigEnvelopeId`, `BoundReasonCode`, `BoundLimitingLayer`
(`System|Source|Surface|ChannelEnvironment|Plan|User`).

`NumericBound(int? Min, int? Max, int? Default)` — single-layer `Min <= Max`
else **Throw** (wiring defect). `ConfigBoundConstraint(Layer, SettingKey
Key, NumericBound Bound, BoundReasonCode ReasonCode, PlanTierId?
RequiredPlan, UpgradeActionKey? UpgradeActionKey, NonEmptyString? Message)`.
`ISurfaceConfigEnvelope(ConfigEnvelopeId Id, FeatureSurface Surface,
IReadOnlyList<ConfigBoundConstraint> Bounds, IReadOnlySet<NonEmptyString>
AllowedTransportTiers)`. `IConfigBoundsContributor` — OCP seam for
Source/ChannelEnvironment/Plan/future layers.

`ConfigClampOutcome` `[Union]`: `Unclamped` ·
`ClampedBySafety(Layer, ReasonCode, Message?)` ·
`ClampedBySurface(EnvelopeId, ReasonCode, Message?)` ·
`ClampedByPlan(RequiredPlan, UpgradeActionKey, Message?)` ·
`DisjointFallback(MinOwner, MaxOwner, ReasonCode)`.

`EffectiveNumericResolution(SettingKey Key, int Requested, int Effective,
int? EffectiveMin, int? EffectiveMax, BoundLimitingLayer LimitingLayer,
ConfigClampOutcome Outcome, IReadOnlyList<ConfigBoundConstraint>
EvaluatedConstraints)`.

### 2.4 Worked matrix (`MaxRequestsPerMinute`)

| Surface | System | Source | Surface | Plan | Requested | Effective | LimitingLayer / Outcome |
|---|---|---|---|---|---|---|---|
| Admin | 1..300 | Nafezly 1..6 | 1..120 | Pro | 50 | **6** | `ClampedBySafety(Source)` |
| Mobile | 1..300 | Mostaql 1..60 | 1..10 | Pro | 30 | **10** | `ClampedBySurface(Mobile)` |
| Desktop | 1..300 | Mostaql 1..60 | 1..24 | — | 5000 (tampered) | **24** | `ClampedBySurface(Desktop)` |
| Desktop | 1..300 | Mostaql 1..60 | 1..24 | Free 1..4 | 15 | **4** | `ClampedByPlan(pro, key)` |
| Any | 1..300 | Nafezly 1..6 | 1..120 | Free 1..6 | 10 | **6** | `ClampedBySafety(Source)` — tie: Source beats Plan |
| Any | — | Min 20 vs Max 6 | — | — | 15 | **6** | `DisjointFallback(MaxOwner=Source)` |

`PollIntervalSeconds` and `MaxConcurrentDetailFetches` follow the same law
with their own per-layer bounds (intervals fail closed to the *highest*
min = slowest safe cadence).

### 2.5 Enforcement points

- `SourcePipelineFactory` resolves `MaxRequestsPerMinute`,
  `PollIntervalSeconds`, `MaxConcurrentDetailFetches` through
  `EffectiveConfigResolver.Resolve` at startup **and** on live settings
  apply — eliminating the unclamped limiter permanently.
- `AdminRuntimeSettings`/`SourceRuntime` drop `Math.Clamp(…,1,28)` and
  `1..4`; validation runs through `AdminConfigEnvelope` + resolver.
- `SettingsCatalog` gains explicit system safety `Max` on rate/concurrency
  rows; `ISourceDescriptor.MaxRequestsPerMinute` becomes explicit per
  source (Mostaql documented cap; Nafezly/Upwork stay `6`).
- Surface envelopes: `DesktopConfigEnvelope` (`RPM 1..24`,
  `ConcurrentFetches 1..4`), `MobileConfigEnvelope` (`RPM 1..10`,
  `ConcurrentFetches 1..2`), `AdminConfigEnvelope` (`RPM 1..120`,
  `WorkerCount 1..8`), `TelegramConfigEnvelope` (`RPM 0..0` — consumes
  Platform API only, never scrapes). `AllowedTransportTiers` intersect
  with `ISourceDescriptor.TransportRequirement` per the transport ADR.

### 2.6 UI provenance

`EffectiveNumericResolution.Outcome` drives badges: `ClampedBySafety` /
`ClampedBySurface` → neutral technical hint ("Limited by Nafezly safety
limit: 6/min"), **never a paywall**; `ClampedByPlan` → badge + inline
upgrade CTA via `IAccessUpgradeHandler`; `DisjointFallback` → diagnostic
warning surfaced to operators.

---

## 3. Anti-patterns (gate-enforced)

- Showing a paywall/upgrade CTA for `Hidden`, `Forbidden`,
  `ClampedBySafety` (`System`/`Source`/`ChannelEnvironment`), or
  `ClampedBySurface`.
- `ClampedByPlan` when a `Source`/`Surface` ceiling ties the plan cap
  (safety-first tie-break forbids it).
- Storing pricing tiers, quotas, or RBAC inside `/ff` flags.
- Synchronous billing/quota API calls inside `Evaluate`/`Resolve`.
- `PrivateAssets="all"` on `Dunet`; `Dunet` reference in `Types` or
  `Capabilities`; domain literals (flag keys, source ids, plan names,
  host magic numbers `28/120/24/10/6`) inside `Foundation/Core/Access` or
  `Core/Configuration`.
- Duplicate `AccessSoulId`/`AccessTierRank`; null soul/envelope; single-layer
  `Min > Max` (all Throw at wiring time).
- Rendering `0`/`"N/A"` for `Unavailable` capabilities (fc rule carried
  forward).
