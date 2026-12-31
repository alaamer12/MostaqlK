# Feature flags

The registry of every flag in this project, plus a **Flag Dossier** (a folder
with `index.md`) for the flags that are hard to undo: features closed by
removing code, features on several platforms, or anything with data/migration
impact. Simple flags are just a row here.

- Tier: **`scale`** (`ff.config.json`) — enforced `<type>.<domain>.<sub_feature>[.<scope>]`
  naming, mandatory owner / review-by / cleanup-ticket / parent metadata.
- A flag without an owner and a `Review by` date does not ship.
- Closing a feature by removing code requires a dossier **in the same change**.
- When a flag is retired, its row is removed; its dossier (if any) stays with
  status `retired` as history.
- Keep this table in sync with
  `python ~/.gemini/config/skills/ff/scripts/ff_check.py --dir docs/feature-flags --write-registry`.

## Canonical keys vs legacy aliases

The canonical `scale` keys below are the only keys new code may reference.
During the two-step migration (see
[`../decisions/ff-scale-and-fc-matrix-architecture.md`](../decisions/ff-scale-and-fc-matrix-architecture.md)),
each canonical key dual-reads its legacy `lite` key
(`core.personalization`, `mobile.background_polling`, `platform.api_v1`,
`telegram.*`) when no canonical override is set. Legacy aliases are deleted
one release cycle after every host ships canonical-key builds.

<!-- ff-registry:start -->
<!-- Generated table — do not hand-edit rows; regenerate via `ff_check.py --write-registry`. -->
| Key | Title | Type | Mode | Status | Parent | Platforms | Owner | Review by | Cleanup ticket | Dossier |
|---|---|---|---|---|---|---|---|---|---|---|
| ops.analytics.bid_history.enabled | Bid history & competitor analysis kill switch | ops | soft-gate | on | — | desktop,mobile,admin | platform | 2027-06-24 | — | [dossier](ops.analytics.bid_history.enabled/index.md) |
| ops.diagnostics.parity_metrics.enabled | Parity/drift metrics emission kill switch | ops | soft-gate | on | — | all | platform | 2027-06-01 | — | [dossier](ops.diagnostics.parity_metrics.enabled/index.md) |
| ops.flow.adaptive_governor.enabled | Adaptive dual-loop flow governor kill switch | ops | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin,telegram | core-pipeline | 2027-06-30 | FLOW-101 | [dossier](ops.flow.adaptive_governor.enabled/index.md) |
| ops.flow.write_coalescing.enabled | SQLite write-barrier micro-batch coalescing kill switch | ops | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin,telegram | core-storage | 2027-06-30 | FLOW-102 | [dossier](ops.flow.write_coalescing.enabled/index.md) |
| ops.mobile.background_polling.enabled | Mobile background polling kill switch | ops | soft-gate | on | — | mobile | mobile | 2027-06-24 | — | [dossier](ops.mobile.background_polling.enabled/index.md) |
| ops.personalization.module.enabled | Profile & personalization module kill switch | ops | soft-gate | on | — | desktop,mobile,admin | platform | 2027-06-24 | — | [dossier](ops.personalization.module.enabled/index.md) |
| ops.platform_api.v1.enabled | Platform API v1 group kill switch | ops | soft-gate | on | — | admin,telegram,web | admin | 2027-06-24 | — | [dossier](ops.platform_api.v1.enabled/index.md) |
| ops.sources.elharefa_fallback.enabled | Elharefa Playwright browser fallback | ops | soft-gate | off | rel.sources.elharefa.enabled | admin | admin | 2027-06-01 | — | [dossier](ops.sources.elharefa_fallback.enabled/index.md) |
| ops.sources.module.enabled | Monitored-sources module master kill switch | ops | soft-gate | on | — | desktop,mobile,admin,telegram,web | platform | 2027-06-24 | — | [dossier](ops.sources.module.enabled/index.md) |
| ops.telegram.delivery.enabled | Telegram outbound delivery kill switch | ops | soft-gate | on | ops.telegram.module.enabled | telegram | telegram | 2027-06-01 | — | [dossier](ops.telegram.delivery.enabled/index.md) |
| ops.telegram.module.enabled | Telegram bot module kill switch | ops | soft-gate | on | — | telegram | telegram | 2027-06-01 | — | [dossier](ops.telegram.module.enabled/index.md) |
| ops.telegram.signups.enabled | Telegram signup/onboarding flow kill switch | ops | soft-gate | on | ops.telegram.module.enabled | telegram | telegram | 2027-06-01 | — | [dossier](ops.telegram.signups.enabled/index.md) |
| rel.mobile.cloud_push_mode.enabled | Mobile CloudPush 24/7 delivery mode rollout | release | soft-gate | draft | ops.sources.module.enabled | mobile | mobile-platform | 2027-09-30 | FLOW-103 | [dossier](rel.mobile.cloud_push_mode.enabled/index.md) |
| rel.sources.mostaql.enabled | Mostaql source rollout (fully shipped) | release | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-102 | [dossier](rel.sources.mostaql.enabled/index.md) |
| rel.sources.nafezly.enabled | Nafezly source rollout (fully shipped) | release | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-103 | [dossier](rel.sources.nafezly.enabled/index.md) |
| rel.sources.upwork.enabled | Upwork source rollout (Desktop-Canary reference) | release | soft-gate | draft | ops.sources.module.enabled | desktop | platform | 2027-02-24 | SRC-101 | [dossier](rel.sources.upwork.enabled/index.md) |
| rel.sources.elharefa.enabled | Elharefa source rollout | release | soft-gate | draft | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-102 | [dossier](rel.sources.elharefa.enabled/index.md) |
| rel.telegram.delivery.digest_batching | Telegram digest batching rollout | release | soft-gate | rolling-out | ops.telegram.delivery.enabled | telegram | telegram | 2027-06-01 | TG-201 | [dossier](rel.telegram.delivery.digest_batching/index.md) |
| rel.telegram.queries.saved_queries | Telegram saved-queries rollout | release | soft-gate | rolling-out | ops.telegram.module.enabled | telegram | telegram | 2027-06-01 | TG-203 | [dossier](rel.telegram.queries.saved_queries/index.md) |
| rel.telegram.transport.webhook_mode | Telegram webhook transport rollout | release | soft-gate | rolling-out | ops.telegram.module.enabled | telegram | telegram | 2027-06-01 | TG-202 | [dossier](rel.telegram.transport.webhook_mode/index.md) |
<!-- ff-registry:end -->

## Data Safety Rule

**Data is never what you turn off.** Toggling a flag off disables feature
behavior/surfaces only — never drop database tables, columns, or persisted
user data when a flag is switched off. Schema changes remain separate
expand/contract migrations (see
[`../decisions/ff-scale-and-fc-matrix-architecture.md`](../decisions/ff-scale-and-fc-matrix-architecture.md)).

## Operations

Recurring governance for the `scale` tier. Run from the repo root; the
`ff` skill scripts live under the operator's skill directory
(`ff_check.py`, `ff_audit.py`, `ff_init.py`, `ff_new.py`).

### Monthly audit

```bash
python "$USERPROFILE/.gemini/config/skills/ff/scripts/ff_audit.py" --root . --dir docs/feature-flags --age
python "$USERPROFILE/.gemini/config/skills/ff/scripts/ff_check.py" --dir docs/feature-flags --root . --drift --strict
```

`ff_audit.py --age` surfaces stale `review_by` dates and aging rollouts;
`ff_check.py --drift --strict` re-verifies every dossier surface anchor
against the live tree. Both must exit clean; the same checks are enforced
per-PR by `FeatureFlagGate` (G7) inside ParserTests, which runs in
`tools/quality-gate.ps1` and CI.

### Kill-switch drill (post-incident cadence)

Drills prove the OFF path end to end — run quarterly and after any
incident where a flag was flipped:

1. Pick a non-destructive `ops.*` flag (never drill on `rel.*` release
   flags or the `ops.platform_api.v1.enabled` group switch in production).
2. Apply a scoped override:
   `POST /api/v1/admin/flags/{flagKey}:override` with a mandatory `reason`
   and short expiry — never a bare status flip for drills.
3. Verify OFF on the real surface: the gated endpoint returns the same
   response shape as "never existed" (404 / empty payload), the facade
   reports disabled, and the authority-bus cascade reaches descendants.
4. `POST /api/v1/admin/flags/{flagKey}:clearOverride` and verify the
   surface recovers without restart (host-level env overrides excepted —
   those need a redeploy by design).
5. Record the drill outcome in the flag's dossier `## Drift log`.

### Retired-alias hold rule

`LegacyAliases` (`capabilities/.../FeatureFlags/LegacyAliases.cs`) is a
two-step bridge: Step A dual-reads the 10 retired `lite` keys; **Step B
deletes the table only after one full release cycle** AND only when the
minimum supported app version is ≥ the first build that reads canonical
keys exclusively. Do not remove it early — installed clients still carry
legacy env/settings names.

### Closed-flag test convention

When a flag is closed by deleting its consumer (hard-off), park its OFF/Fuzz
tests with `[Trait("Category", "DormantFF")]` instead of deleting them, and
keep the tombstone `404`/existence-hiding test active permanently — it is
the proof the flag stays invisible forever. Currently no `hard-off` flags
exist; the first closure establishes the pattern.
