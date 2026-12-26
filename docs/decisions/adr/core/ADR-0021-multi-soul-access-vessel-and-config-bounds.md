# ADR-0021 — Multi-Soul Access Vessel & 6-Layer Scoped Configuration Bounds

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-12-26                                                          |
| Deciders       | Owner directive + `ff-fc-access-vessel-followup-plan.md`            |
| Technical area | Access control, monetization seams, configuration bounds, `/ff` × `/fc` |
| Supersedes     | — (extends ADR-0005 rate-policy ceilings and the ff-scale ADR)      |
| Superseded by  | —                                                                   |

## Decision

Replace the bare-`PlainBool` collapse of gated features with two
complementary, domain-pure engines in `packages/MostaqlK.Foundation`:

1. **Access Vessel** (`Core/Access/`) — a fixed-tier `ladder` that routes
   every gated decision through ordered independent authority "souls",
   returning a typed `AccessVerdict` union with `RemediationAction` and an
   `AccessAuditTrail`. Tiers: **10** `FeatureFlagSoul` (`/ff`, OFF →
   `Hidden`, never a paywall) → **20** `SecurityPolicySoul` (RBAC deny →
   `Forbidden`) → **30** `HostCapabilitySoul` (`UnsupportedOnHost`) →
   **40** `SourceCapabilitySoul` (`/fc`; `Unavailable` →
   `UnavailableBySource` short-circuit, `Partial` → `PassWithCaveat`
   continues) → **50** `EntitlementPlanSoul` (`RequiresUpgrade` +
   `UpgradePresentationMode`) → **60** `UsageQuotaSoul` (`QuotaExceeded`) →
   **99** `Allowed`/`Degraded`.
2. **Scoped Configuration Bounds** (`Core/Configuration/`) —
   `EffectiveConfigResolver` intersects six ordered layers (System → Source →
   Surface → Channel×Environment → Plan → User) via
   `EffectiveMin = max(Mins)`, `EffectiveMax = min(Maxes)`, safety-first
   tie-breaking, and disjoint-interval fail-closed `DisjointFallback`.

Union types (`AccessVerdict`, `RemediationAction`, `SoulStepOutcome`,
`ConfigClampOutcome`) use **Dunet 1.16.2** referenced **only** in
`MostaqlK.Foundation` (no `PrivateAssets="all"` — v1.11+ ships `[Union]` in
the runtime assembly; `PrivateAssets` hides it → CS0246). `Types` and
`Capabilities` keep zero `PackageReference`s per `TopologyBoundaryGate`.

## Context — audited defects this resolves

Verified in live code on `feat/ff-scale-fc-matrix` + transport merge:

- `runtime/.../SourcePipelineFactory.cs:~81` builds `TokenBucketRateLimiter`
  from stored `MaxRequestsPerMinute` with only `Math.Max(1, …)` — **no
  ceiling**; a stored `5000` RPM is honored.
- `sources/MostaqlK.Sources.Mostaql/MostaqlSource.cs:53` declares
  `DefaultRequestsPerMinute = 2` but **no `MaxRequestsPerMinute`** → silent
  `int.MaxValue` inheritance (`ISourceDescriptor.cs:100`).
- `runtime/.../SettingsCatalog.Builtin.cs` `MaxRequestsPerMinute` and
  `MaxConcurrentDetailFetches` rows are `Min = 1` with **no Max**.
- `apps/admin/.../AdminRuntimeSettings.cs:12-13,60-65` and
  `Ingestion/SourceRuntime.cs` (`CeilingRpm = 28`, `Math.Clamp(…, 1, 28)`,
  workers `1..4`) hardcode bounds outside `SettingsCatalog` — Admin frozen
  at 28 while Desktop/Mobile have no upper wall.
- `IFeatureFlagEvaluator` exposes only `IsEnabled → PlainBool`;
  `FlagEvaluationResult.Origin`/`MatchedRuleId` are computed then discarded;
  `FlagsApiModule` `GET /flags/evaluate` returns bare `key: bool`.
- `FeatureAccess.cs` is hardwired to exactly two authorities (`/ff` + `/fc`)
  with no room for entitlement/quota/security souls (OCP violation) and no
  remediation intent.
- `SettingsScope` has only `Global`/`PerSource` while `LayerAxis` already
  defines `Source`/`Channel`/`Surface`/`Environment` — bounds cannot vary
  per surface/channel/env/plan.
- When a clamp fires (e.g. requesting 20 RPM on Nafezly capped at 6), no
  typed provenance says *which layer* imposed the wall.

## Options considered

- **Casbin.NET / OpenFGA / AWS Cedar / Oso** — full policy engines: heavyweight
  services or large dependency trees for a six-authority ladder; rejected —
  our authorities are already implemented; we need ordering + verdicts, not
  a policy language.
- **Microsoft.FeatureManagement v4 / OpenFeature** — flag-delivery SDKs, not
  multi-authority access verdicts; rejected — `/ff` already owns flags behind
  `IFeatureFlagSource` (Date-Don't-Marry seam preserved).
- **NRules / RulesEngine** — rule engines for the souls: rejected — souls are
  fixed, ordered, typed ports, not user-authored rules; a rules engine adds
  a DSL where a `ladder` of typed souls is simpler and gate-auditable.
- **OneOf / Dunet** — both generate discriminated unions; **Dunet 1.16.2
  chosen**: source-generator, Native-AOT-safe, `[Union]` attribute ships in
  the runtime assembly (OneOf requires `PrivateAssets`-unsafe packaging in
  this topology and has heavier API surface). Constraint honored: referenced
  only in Foundation.
- **Per-call-site `if` chains for bounds** — rejected: that is the audited
  defect; one pure intersection engine with provenance is the fix.

## Rationale

- **Fixed tiers, not a registry of arbitrary souls:** the plan's 10→60+99
  ordering is a `ladder` (first-match semantics, deny-overrides); souls are
  registered once per composition root via `AccessPipelineBuilder` with
  startup validation (unique `AccessSoulId`, valid `AccessTierRank`).
- **`Partial` continues, never short-circuits:** Tier-40 `PassWithCaveat`
  records a caveat and lets Tiers 50–60 still apply — a partially-supported
  feature on a free plan still yields `RequiresUpgrade`, not a fake
  `UnavailableBySource`.
- **Never paywall for `Hidden`/`Forbidden`/`ClampedBySafety`/`ClampedBySurface`:**
  ops-off and security-denied features must look nonexistent; safety/surface
  clamps are technical explanations, not upgrade levers.
- **Tie-break law:** when two layers tie on the same effective bound
  (e.g. Source Max = Plan Max = 6), the **higher-safety/lower-rank layer
  wins attribution** (`System` < `Source` < `Surface` < `ChannelEnvironment`
  < `Plan`) so the UI never sells an upgrade that cannot lift the cap.
- **Zero I/O in `decide`:** souls and `EffectiveConfigResolver.Resolve` run
  purely against lock-free snapshots (`LocalEntitlementSnapshotCache`,
  `LocalFlagSnapshotCache`); billing APIs are never called synchronously on
  hot paths — snapshot sources use `Result<T, DomainError>` ACC-001..008.
- **Extends, not replaces:** `/ff` stays Tier 10; `/fc` stays Tier 40;
  `FeatureAccess.Check` keeps working via delegation; ADR-0005's numeric
  ceilings become *Surface-envelope + Source-descriptor* bounds resolved by
  the same engine (28 RPM was an arbitrary hardcode; the envelope now owns
  it as data).

## Mermaid — Access Vessel

```mermaid
flowchart TD
  A[AccessPipeline.Evaluate] --> B{Tier 10 FeatureFlagSoul}
  B -- OFF --> H[Hidden → 404/silent]
  B -- ON --> C{Tier 20 SecurityPolicySoul}
  C -- deny --> F[Forbidden → 403 ContactAdmin/VerifyAccount]
  C -- pass --> D{Tier 30 HostCapabilitySoul}
  D -- lacks --> U[UnsupportedOnHost]
  D -- pass --> E{Tier 40 SourceCapabilitySoul /fc}
  E -- Unavailable --> S[UnavailableBySource + SuggestedSources]
  E -- Partial --> E2[PassWithCaveat → continue]
  E -- Full --> E2
  E2 --> G{Tier 50 EntitlementPlanSoul}
  G -- unentitled --> R[RequiresUpgrade + PresentationMode + ActionKey]
  G -- entitled/missing-snap non-commercial --> I{Tier 60 UsageQuotaSoul}
  I -- exhausted --> Q[QuotaExceeded + ResetAtUtc + ActionKey]
  I -- ok --> L{Tier 99}
  L -- caveats --> Dg[Degraded + AuditTrail]
  L -- clean --> Al[Allowed + AuditTrail]
```

## Mermaid — 6-Layer Bounds Intersection

```mermaid
flowchart LR
  subgraph Layers
    L1[1 System 1..300] --> I1[EffectiveMin=max / EffectiveMax=min]
    L2[2 Source e.g. Nafezly 1..6] --> I1
    L3[3 Surface e.g. Mobile 1..10] --> I1
    L4[4 Channel×Env] --> I1
    L5[5 Plan e.g. Free 1..4] --> I1
    L6[6 User requested 15] --> I1
  end
  I1 --> C{Min<=Max?}
  C -- yes --> CL[Clamp → Effective + LimitingLayer + Outcome]
  C -- no --> DF[DisjointFallback → safest bound + diagnostic]
```

## Consequences

- New Types brands: `AccessSoulId`, `FeatureId`, `PlanTierId`,
  `QuotaMetricId`, `PolicyCode`, `UpgradeActionKey`, `AccessTierRank`,
  `AccessTierRanks`, `ConfigEnvelopeId`, `BoundReasonCode`,
  `BoundLimitingLayer` — all in `PublicAPI.Unshipped.txt`.
- `IFeatureFlagEvaluator` gains `Evaluate → FlagEvaluationResult`
  (provenance preserved); facades keep `PlainBool` kill-switches and add
  verdict-returning methods for gated features.
- Admin gains 7 normalized entitlement tables (`billing_plans`,
  `plan_feature_entitlements`, `plan_quota_limits`, `plan_config_bounds`,
  `subject_subscriptions`, `subject_quota_usage`,
  `upgrade_callback_intents`) + `GET /api/v1/access/evaluate`,
  `POST /api/v1/access/upgrade-intents`, admin plan CRUD — reusing
  ETag/`If-Match`/`Idempotency-Key`/`BoundedBodyReader`/RFC 9457.
- `AccessVesselGate` (ParserTests) mechanically bans: Dunet outside
  Foundation, domain literals in `Core/Access|Configuration`, raw plan-name
  branching, duplicate soul ids/tiers, and the removed `Math.Clamp(…,1,28)`
  hardcodes.
- Golden matrices prove: ops-off+free→`Hidden` (never paywall),
  rbac-deny→`Forbidden`, fc-unavailable→`UnavailableBySource`,
  fc-partial+free→`RequiresUpgrade`, tie `Source=Plan=6`→`ClampedBySafety`
  (never `ClampedByPlan`), disjoint→`DisjointFallback`.
- Transport-tier bounds integrate with the transport ADR: surface envelopes
  declare `AllowedTransportTiers` intersected against
  `ISourceDescriptor.TransportRequirement`.

## Reversal boundary

Both engines are additive seams: `AccessPipeline` can be bypassed by calling
souls directly (legacy `FeatureAccess.Check` keeps working during
migration); `EffectiveConfigResolver` can be bypassed by reading settings
directly (the old clamps remain as fallback until Phase 2 removes them).
Removing the vessel means deleting `Core/Access/`, the six souls, the
entitlement schema module, `AccessApiModule`, and gate wrappers — flags,
capabilities, and settings are untouched (no data ownership). Removing the
bounds engine means restoring per-site `Math.Clamp` calls — the catalog and
descriptor ceilings remain valid either way.
