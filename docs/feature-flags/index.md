# Feature Flags (`scale` tier)

This repository uses `/ff` at the **`scale`** tier: enforced hierarchical
`<type>.<domain>.<sub_feature>[.<scope>]` keys, a machine-managed registry,
mandatory owner / review-by / cleanup-ticket / parent metadata, per-flag Flag
Dossiers for hard-to-reverse features, and `ff_check.py` / `ff_audit.py`
governance. Architecture and migration rationale:
[`../decisions/ff-scale-and-fc-matrix-architecture.md`](../decisions/ff-scale-and-fc-matrix-architecture.md).

## Map

| Document | Scope |
| -------- | ----- |
| [`README.md`](README.md) | **Canonical flag registry** — the 11-column `ff-registry` table inside `<!-- ff-registry:start/end -->` markers, plus the legacy-alias migration note and the data-safety rule |
| [`ff.config.json`](ff.config.json) | Tier configuration consumed by `ff_check.py` / `ff_audit.py` (`scale`, enforced naming, required metadata, `code_roots`) |
| `<flag-key>/index.md` | **Flag Dossier** — this repo requires one per catalog flag (full 17-field form), enforced by `FeatureFlagGate` G7 in ParserTests; `ff.config.json`'s `dossier_required_for` (`hard-off`, `multi-platform`) is only the `ff_check.py` tool minimum |

## Evaluation model (summary)

Flags resolve through a single 6-step chain evaluated once per
request/poll-tick/VM-activation and captured as a snapshot:

1. Ancestor ceiling (parent `ops.*` OFF ⇒ every child OFF)
2. `IAuthorityBus` runtime override (`FeatureFlagOverridden` /
   `FeatureFlagOverrideCleared`)
3. Environment variable `MOSTAQLK_FF_<KEY>` (`.`/`-` → `_`, uppercased;
   canonical key first, legacy alias second during migration)
4. `IFeatureFlagSource` (settings repository → admin SQLite authority →
   remote snapshot cache, per host)
5. `FlagTargetingRule[]` (surface × channel × environment × source ×
   app-version × capabilities × rollout permille)
6. Compiled `SafeDefault` — chosen per flag, not per type alone: `true` for
   `ops` and for `release` flags that already shipped (`rel.sources.mostaql`,
   `rel.sources.nafezly` default ON so an absent override never darks a live
   source); `false` for unreleased `release`/`experiment`/`permission` flags

Surfaces never call the evaluator directly: each host exposes a domain facade
(`ISourcesFeatureFacade`, `IFlowControlFeatureFacade`,
`IPersonalizationFeatureFacade`, `IAnalyticsFeatureFacade`,
`IMobileFeatureFacade`, `IPlatformApiFeatureFacade`,
`ITelegramFeatureFacade`) so UI and business logic read capabilities, not flag
keys.

**`/ff` is Tier 10 of the Access Vessel**
([`../architecture/access-and-configuration-bounds.md`](../architecture/access-and-configuration-bounds.md),
ADR-0021): the `FeatureFlagSoul` answers "is this code live for this
surface/channel/env?" only. A flag `OFF` yields `Hidden` — a nonexistent
feature, never a paywall. Pricing plans, quotas, and RBAC permissions MUST
NOT be stored in flags; they belong to the Tier-20 `SecurityPolicySoul`,
Tier-50 `EntitlementPlanSoul`, and Tier-60 `UsageQuotaSoul`.

## Tier-owned catalogs

Each host owns its flag keys in exactly one catalog; cross-surface product
flags live in `capabilities/MostaqlK.Capabilities`. Call sites never see raw
keys — they go through the domain facades (`ISourcesFeatureFacade`,
`IFlowControlFeatureFacade`, `IPersonalizationFeatureFacade`,
`IAnalyticsFeatureFacade`, `IMobileFeatureFacade`,
`IPlatformApiFeatureFacade`, `ITelegramFeatureFacade`).

| Catalog | Owning tier | Keys |
| ------- | ----------- | ---- |
| `MostaqlKFlags` | `capabilities/MostaqlK.Capabilities/Core/FeatureFlags/` | `ops.sources.module.enabled`, `ops.flow.adaptive_governor.enabled`, `ops.flow.write_coalescing.enabled`, `ops.personalization.module.enabled`, `ops.analytics.bid_history.enabled`, `ops.diagnostics.parity_metrics.enabled`, `rel.mobile.cloud_push_mode.enabled`, `rel.sources.mostaql.enabled`, `rel.sources.nafezly.enabled`, `rel.sources.upwork.enabled`, `rel.sources.elharefa.enabled` |
| `MobileFlags` | `apps/mobile/Features/Flags/` | `ops.mobile.background_polling.enabled` |
| `AdminFlags` | `apps/admin/src/MostaqlK.Admin/FeatureFlags/` | `ops.platform_api.v1.enabled`, `ops.sources.elharefa_fallback.enabled` |
| `TelegramFlags` | `apps/telegram/FeatureFlags/` | `ops.telegram.module.enabled`, `ops.telegram.delivery.enabled`, `ops.telegram.signups.enabled`, `rel.telegram.delivery.digest_batching`, `rel.telegram.transport.webhook_mode`, `rel.telegram.queries.saved_queries` |

## Legacy `lite` aliases (migration window)

`LegacyAliases` (Capabilities) dual-reads the 10 retired `lite` keys
(`core.personalization`, `mobile.background_polling`, `platform.api_v1`,
`telegram.*`) — env vars and `ff_*` settings stored under the legacy name
still resolve when the canonical key is unset. Aliases are removed one
release cycle after every host ships canonical-key builds (ADR two-step
migration).

## Data Safety Rule

**Data is never what you turn off** — the canonical statement lives in
[`README.md`](README.md) next to the registry; it binds every flag and every
host.
