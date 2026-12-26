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
