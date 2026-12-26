---
key: ops.diagnostics.parity_metrics.enabled
title: Parity/drift metrics emission kill switch
status: on
mode: soft-gate
type: ops
scope: full
platforms: all
owner: platform
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-01
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket:
parent:
flag_source: MostaqlKFlags.OpsDiagnosticsParityMetrics (capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs); consumed by ParityMetricsObserver via IFeatureFlagEvaluator
safe_default: on
---

# Parity/drift metrics emission kill switch

> **Quick card.** State: `on` · Mode: `soft-gate` · Owner: platform · Review by: 2027-06-01
> **Close:** flag OFF — `ParityMetricsObserver` stops emitting passive
> parity/drift metrics; ingestion and UI are unaffected.
> **Reopen:** flag ON (safe default) — metrics flow resumes on the next
> observer tick. No code change is ever needed.

## What it is

Ops kill switch for the passive parity/drift telemetry emitted by
`ParityMetricsObserver` (runtime/MostaqlK.Runtime). It is a cross-surface
product flag in `MostaqlKFlags`, evaluated through the surface's
`IFeatureFlagEvaluator` — never a per-host setting.

## Why it is flagged

Metrics emission is observability surface area: a defect or cardinality
explosion in the observer must be stoppable in production without a deploy.
The flag ships `on` (its safe default) because the metrics are low-volume and
diagnostic value is high during the /fc rollout.

## Close / reopen

- **Close:** set the flag `off` via the admin flag authority or an
  `MOSTAQLK_FF_OPS_DIAGNOSTICS_PARITY_METRICS_ENABLED=false` host env override.
- **Reopen:** clear the override / set `on`; the observer re-subscribes on the
  next authority reload — no restart required.

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/MostaqlKFlags.cs` | `OpsDiagnosticsParityMetrics` | gated | catalog definition (done) | n/a |
| 2 | api | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/FeatureFacades.cs` | `CanEmitParityMetrics` | gated | facade read (done) | n/a |
| 3 | ui | `runtime/MostaqlK.Runtime/Services/Diagnostics/ParityMetricsObserver.cs` | `OpsDiagnosticsParityMetrics` | gated | observer constructed disabled; idles | n/a |
| 4 | test | `apps/admin/tests/MostaqlK.Engine.Tests/ParityMetricsObserverTests.cs` | `ParityMetricsObserver` | gated | flag-off cases (done) | n/a |

## How to close

Flag `off` via admin authority or env override
(`MOSTAQLK_FF_OPS_DIAGNOSTICS_PARITY_METRICS_ENABLED=false`). The
`ParityMetricsObserver` is constructed with `IsEnabled=false` and stays
idle for the process lifetime — emission is sampled once at construction,
so a mid-run flip takes effect on the next host start. Ingestion, parsing,
and UI are unaffected either way: this is passive telemetry, not a feature
gate.

## How to reopen

1. Set the flag back `on` via admin authority or env override.
2. Restart the host (or reconstruct the observer) — `IsEnabled` is sampled
   once at construction, so a live flip alone does not resume emission.
3. Verify the next daily JSONL rollup lands under
   `{metricsRoot}/parity/`.

## Data and migrations

None. Emitted files live under the diagnostics output directory; OFF
skips writes entirely (no partial/corrupt files).

## Verification

- **Prove OFF:** `CanEmitParityMetrics` false → observer constructed
  disabled → no output file (`ParityMetricsObserverTests` flag-off case).
- **Prove ON:** flag on at construction → daily JSONL rollup lands with
  bounded file count (`MaxFilesPerDay` suppression still applies).
- **Invariant tests:** `ParityMetricsObserverTests` (aggregation, rotation,
  suppression), `FeatureAndCapabilityShorthandsTests` facade cases.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; replaces
  the retired lite alias `core.parity_metrics` (see `LegacyAliases`).
