# Decision record — Core Feature Flags (lite tier) and Personalization Data Safety

- date: 2026-12-07 · commit: b9c5771 · app-version: maui 1.0.4.dev121 / admin
  1.0.2
- decided by: engineering architecture update · status: active · supersedes /
  superseded by: none

## Decision

We adopt minimal `lite`-tier feature flag support in
`packages/MostaqlK.Engine/Core/FeatureFlags/` (`FeatureFlags`,
`IFeatureFlagEvaluator`, `FeatureFlagEvaluator`, `FeatureSurface`) and
`docs/feature-flags/` (`ff.config.json`, `README.md`), with all declared flags
(`core.personalization`, `core.bid_history`) defaulting to enabled (`true`)
across `MauiDesktop`, `MauiAndroid`, and `AdminWeb`, while keeping v4
personalization and bid-history database tables unconditional in `core`.

### Context

- **Question:** How should v4 personalization (`core.personalization`) and
  bid-history (`core.bid_history`) features be toggleable across desktop,
  mobile, and admin surfaces without fragmenting SQLite schemas or introducing
  a heavy feature-flag infrastructure?
- v4 personalization tables (`profile_snapshots`, `user_profile`,
  `user_profile_tags`, `performers`, `project_bidders`, `user_bids`) are part
  of `core` v8/v10 (`0008_add_competitor_analysis.sql` /
  `0000_bootstrap_v10.sql`), and Admin v5 adds `project_bid_observations`.
- We need an operational kill switch / override path for v4 surfaces without
  risking schema divergence or accidental data deletion when a flag is switched
  off, and without gating every minor code change behind flags.

### Options considered

- **Compile-time `#if` directives per host/feature** — cannot be toggled at
  runtime via settings or environment variables and conflicts with `MostaqlK`'s
  file-based variant discipline.
- **Full external or heavy multi-tier feature-flag service** — introduces
  external network/service dependencies, targeting rules, and operational
  overhead unnecessary for two platform-wide ops switches.
- **`lite`-tier `/ff` evaluator defaulting UP (`true`) with unconditional
  `core` data (chosen)** — provides deterministic runtime/env/settings
  overrides in <150 lines of pure `net10.0` code with zero external
  dependencies and clear retirement hygiene.

### Rationale

`FeatureFlagEvaluator` evaluates flags using a simple, deterministic precedence
chain (`runtimeOverrides` → `MOSTAQLK_FF_<KEY>` environment variable →
`ISettingsRepository` global key `ff_<key>` → `FeatureFlags.Defaults`), failing
safely back to defaults if settings storage throws or an env var is malformed,
and defaulting unknown keys to `false` while throwing `ArgumentException` on
blank/null keys.

Crucially, **data is never what you turn off**: toggling `core.personalization`
or `core.bid_history` off only disables runtime surfaces/behaviors. Database
tables and persisted rows remain intact in `core` / `admin.ingestion` so
re-enabling a flag never loses user profiles or bid observations.

Trade-off accepted: flags are coarse boolean switches (no percentage rollouts
or per-user targeting) and require explicit `review-by` cleanup (`2027-06-01`)
so flags do not accumulate indefinitely.

### Consequences

- Both `apps/desktop/MauiProgram.cs` and `apps/mobile/MauiProgram.cs`
  (alongside `apps/admin/src/MostaqlK.Admin/Program.cs`) register
  `IFeatureFlagEvaluator` with the appropriate `FeatureSurface` (`MauiDesktop`
  / `MauiAndroid` vs `AdminWeb`) backed by `ISettingsRepository`.
- Flags can be toggled without rebuilds via `MOSTAQLK_FF_CORE_PERSONALIZATION`
  / `MOSTAQLK_FF_CORE_BID_HISTORY` or global `ff_core_personalization` /
  `ff_core_bid_history` entries in `preferences.dat`.
- Adding a new flag requires: declaring its constant + metadata comment
  (`owner`, `type`, `review-by`) and default in `FeatureFlags.cs`, documenting
  it in `docs/feature-flags/README.md`, and covering it in
  `FeatureFlagsTests.cs`. Retiring a flag removes its call-site branches and
  registry entry in one commit without touching database tables.
- Verified by `FeatureFlagsTests` in
  `apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs`.

### Reversal boundary

Isolated behind `IFeatureFlagEvaluator`
(`packages/MostaqlK.Engine/Core/FeatureFlags/IFeatureFlagEvaluator.cs`).
Upgrading to a higher `/ff` tier or replacing the backend only requires
swapping the `FeatureFlagEvaluator` implementation registered in
`MauiProgram.cs` and `apps/admin/src/MostaqlK.Admin/Program.cs`; removing flags
altogether only removes evaluator calls and `Core/FeatureFlags/` +
`docs/feature-flags/` without any database migration.
