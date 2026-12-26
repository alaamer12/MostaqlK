# Decision record — `scale`-tier `/ff` × full `/fc` multi-dimensional platform matrix

- date: 2026-12-26 · commit: 6492ec9 (base `canary-all`) · branch:
  `feat/ff-scale-fc-matrix` · app-version: n/a (cross-surface architecture)
- decided by: owner directive + `ff-fc-platform-matrix-plan.md` (master
  execution plan) · status: active · supersedes: the `lite`-tier scope of
  [`core-feature-flags-and-personalization.md`](core-feature-flags-and-personalization.md)
  (its data-safety and evaluator-precedence decisions carry forward) ·
  superseded by: none

## Decision

Upgrade MostaqlK's feature-flag system from `lite` to **`scale`** tier and its
capability-parity system (`/fc`) to **full** depth, across every surface —
`apps/desktop`, `apps/mobile`, `packages/MostaqlK.Maui.Shared`, `apps/admin`,
`apps/telegram`, `apps/web`, and the shared 5-tier libraries — as one
coordinated architecture rather than per-app patches.

The design has four load-bearing parts:

1. **Domain-pure flag core.** `packages/MostaqlK.Foundation` gains a neutral
   functional core — `FeatureFlagDefinition`, `FlagEvaluationContext`,
   `FlagTargetingRule`, `FlagEvaluationResult`, `FlagSnapshot`, and a pure
   `FlagRuleEngine` — plus ports (`IFeatureFlagSource`,
   `IFeatureFlagEvaluator`) and Bugfree primitives (`FlagBooleanParser`,
   `StickyBucketHash`, `FlagRuleMatch`, `FeatureFlagErrors` FF-001..FF-008).
   Foundation stays **zero-domain**: no product flag names, no host facades,
   no I/O — enforced by the new `FoundationPurityGate` (G9).
2. **Runtime shell + distributed authority.** `runtime/MostaqlK.Runtime` owns
   `RuntimeFeatureFlagEvaluator` (6-step precedence: ancestor ceiling →
   `IAuthorityBus` override → env var → `IFeatureFlagSource` → targeting
   rules → safe default), `LocalFlagSnapshotCache` (atomic offline snapshot
   with TTL/stale-fallback/corrupt-preservation), and
   `SettingsFeatureFlagSource`. `apps/admin` becomes the 3NF SQLite authority
   (`ff_definitions`, `ff_targeting_rules`, `ff_rule_capabilities`,
   `ff_overrides`) and serves `GET /api/v1/flags/evaluate` (zero-delivery-leak,
   ETag/304) plus operator endpoints `GET/PATCH /api/v1/admin/flags` and
   `:override`/`:clearOverride` under BFLA + ETag/Idempotency-Key/`validateOnly`
   contracts. `apps/telegram` consumes flags through `RemoteFlagSource` into
   the same snapshot cache.
3. **Two-step `lite` → `scale` migration.** The 10 legacy flat keys map to 13
   canonical `scale` keys (`ops.*` / `rel.*`, see
   [`docs/feature-flags/README.md`](../feature-flags/README.md)). Step A adds
   canonical keys that dual-read legacy env/settings when unset; Step B deletes
   `LegacyAliases` one release cycle later. No big-bang rename, no flip risk.
4. **`/fc` completion.** `capabilities/MostaqlK.Capabilities` gains
   `CapabilityAvailability.Partial`, ancestor-walk resolution
   (`SourceCapabilityManifest.Resolve`, fail-closed baseline),
   `ArtifactBindings`, `CapabilityFlagBindings`, `EffectiveSourceCatalog`,
   `CapabilityEvaluator.EvaluateEffective`, `CapabilityDegradationProfile`
   (Bugfree Rule #7 single degradation engine), and `CapabilityErrors`
   FC-001..FC-006 — then every surface wires live `/fc` + `LexiconResolver`
   through per-tier Domain Facades instead of raw flag/capability checks.

## Context

- **Question:** The 2026-12-26 adversarial audit (ledger in
  `ff-fc-platform-matrix-plan.md` §1) verified that the `lite` evaluator
  ignores `FeatureSurface` entirely, `FeatureFlagOverridden` has zero
  publishers, surface enums diverge (`AppSurface` lacks `Telegram`,
  `FeatureSurface` lacks `Web`), Telegram misidentifies as `Admin`, three
  hosts have zero channel isolation, the Platform API leaks flag existence
  (`401` before `404`, distinctive `404` body), `apps/telegram/.env` flag
  overrides silently do nothing, `PollJobService` bypasses the
  `MobileBackgroundPolling` kill switch, `/filter` leaks when
  `TelegramSavedQueries` is OFF, `AdminIngestionStore` drops evaluator
  overrides in its fallback ctor and writes `project_bidders` when
  `CoreBidHistory` is OFF (split-brain vs `EnrichmentWorker`), and the `/fc`
  engine has no `Partial` state, no ancestor walk, ignores `surface`, hardcodes
  bilingual labels, and is bypassed by the Platform API, Telegram (which
  references `MostaqlK.Sources.*` directly — an OCP break), and legacy
  `SourceCapabilities` string flags.
- The `lite` tier cannot express parent/child cascades, targeting rules,
  per-surface/channel/environment scoping, rollout percentages, or the
  governance (owner/review-by/cleanup-ticket/dossier) that 13 flags across 6
  surfaces now require.

### Options considered

- **Keep `lite` + patch leaks individually** — rejected: every fix would be a
  local bandaid; the evaluator still cannot target surfaces, live-reload, or
  express the ops/release hierarchy the product now needs.
- Heavier external flag SaaS (LaunchDarkly/Unleash/OpenFeature) — deferred by
  design: `IFeatureFlagSource` is the Date-Don't-Marry seam; a provider can be
  added later by implementing the port with zero core/app edits (OCP proof in
  plan §4.4).
- **`scale` tier + full `/fc`, docs-first, phased (chosen)** — matches the
  ff skill's scale criteria (40+ flag surface area across teams/platforms,
  master/section switches, "what does this flag do" questions already
  appearing) and the fc skill's arbitrary-depth + OCP mandates.

## Rationale

- **Zero-Domain Purity fixes a real flaw in the earlier draft:** product flag
  names and host facades are forbidden inside `Foundation`; they live in
  `MostaqlKFlags` (Capabilities), `MobileFlags`/`AdminFlags`/`TelegramFlags`
  (owning apps). `FoundationPurityGate` (G9) enforces it mechanically.
- **3NF over JSON blobs:** `ff_targeting_rules` is a real table (NULL =
  wildcard, `CHECK` constraints, `UNIQUE(flag_key, priority)`), capabilities
  per rule are a junction table — queryable, indexable, and FK-cascaded,
  obeying the Dumb-Store SQLite Law and `/api-design-patterns`.
- **Zero-delivery-leak API:** `/api/v1/flags/evaluate` never returns the flag
  table and omits unreleased OFF flag names entirely; `ETag`/`304`,
  `Cache-Control: private`, `Vary: Authorization` — a consumer learns only
  its own effective booleans.
- **Snapshot cache semantics** are explicit: first-launch-offline → compiled
  `SafeDefault`; `304` → refresh timestamp only; error+fresh → cached;
  error+stale → serve stale for `ops` within grace, `FF-004` logged; corrupt
  file → preserved for forensics, never destructively overwritten.
- **`/fc` × `/ff` composition order** (fc `composition-with-ff.md`): flag
  gate evaluated first inside `CapabilityEvaluator.EvaluateEffective` — a
  kill switch uniformly yields `Unavailable`/`DisabledByFlag` with zero
  per-source hacks; manifests stay pure structural truth.

## Consequences

- New public surface in `MostaqlK.Types` (`FlagRuleId`, `BucketSubjectKey`,
  `ReleaseChannel`, `FlagType`, `FlagMode`, `FlagStatus`) and Foundation /
  Capabilities / Runtime — all recorded in `PublicAPI.Unshipped.txt`.
- `FeatureFlagEvaluator` (the `lite` evaluator) is superseded by
  `RuntimeFeatureFlagEvaluator`; `FeatureFlags.cs` flat constants migrate to
  tier-owned catalogs behind `LegacyAliases` dual-read, then are deleted.
- `docs/feature-flags/` becomes `scale`-governed: `README.md` 11-column
  registry (machine-managed), per-flag dossiers for multi-platform/hard-off
  flags, `ff_check.py --strict` + `ff_audit.py --age` in the verification
  loop.
- `ParserTests` gains gates G1–G10 (`FoundationPurityGate`,
  `FacadeBoundaryGate`, extended `FeatureFlagGate` covering
  `apps/telegram`/`apps/web`, `CapabilityAndLexiconGate` hardening,
  `MobileContractsGate` covering `PollJobService`, `EnvironmentHygieneGate`
  code→registry direction).
- Channel isolation extends to `apps/admin` (`MOSTAQLK_CHANNEL`, suffixed
  data-protection/databases, Dockerfile `-p:Channel`), `apps/telegram`
  (`telegram[.canary].sv{N}.db`), and `apps/web` (`APP_CHANNEL` + cookie
  suffix, `MOSTAQLK_ENV` + `tests`/`stg` parity).
- `apps/web` gets `src/lib/flags/stickyBucketHash.ts` verified against shared
  C#/TS golden vectors (`tests/fixtures/ff-sticky-bucket-vectors.json`).

### Reversal boundary

The whole design reverses through one seam: `IFeatureFlagEvaluator` +
`IFeatureFlagSource`. Removing `/ff` scale support means deleting the
Foundation flag core, Runtime evaluator/cache, Admin `ff_*` schema module +
`FlagsApiModule`, and tier flag catalogs — no consumer schema changes (the
Data Safety Rule guarantees flags never owned data). Removing `/fc` depth
means reverting `SourceCapabilityManifest.Resolve` callers to `Find` —
manifests remain the single declaration site either way. The plan's OCP
proof (§4.4) demonstrates that adding a flag, a source, a surface, or a
targeting axis touches zero shared evaluation code.

## References

- Master plan: [`../../ff-fc-platform-matrix-plan.md`](../../ff-fc-platform-matrix-plan.md)
- Registry & config: [`../feature-flags/README.md`](../feature-flags/README.md),
  [`../feature-flags/ff.config.json`](../feature-flags/ff.config.json)
- Predecessor: [`core-feature-flags-and-personalization.md`](core-feature-flags-and-personalization.md)
- Contracts: [`../contract/feature_flag_gating.md`](../contract/feature_flag_gating.md),
  [`../contract/capability_parity_orchestration.md`](../contract/capability_parity_orchestration.md)
- Topology: [`repository-topology.md`](repository-topology.md)
