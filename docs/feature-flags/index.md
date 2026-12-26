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
| `<flag-key>/index.md` | **Flag Dossier** per hard-off or multi-platform flag (full 17-field form); authored as each flag's platform matrix lands |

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
6. Compiled `SafeDefault` (`true` for `ops`, `false` for `release` /
   `experiment` / `permission`)

Surfaces never call the evaluator directly: each host exposes a domain facade
(`ISourcesFeatureFacade`, `IPersonalizationFeatureFacade`,
`IAnalyticsFeatureFacade`, `IMobileFeatureFacade`,
`IPlatformApiFeatureFacade`, `ITelegramFeatureFacade`) so UI and business
logic read capabilities, not flag keys.

## Legacy `lite` constants (migration window)

Until Phase 2 lands the tier-owned catalogs, the compiled constants in
`packages/MostaqlK.Foundation/Core/FeatureFlags/FeatureFlags.cs` remain the
code-facing keys. Each dual-reads its canonical `scale` key first, then the
legacy key, per the precedence chain above. Registry rows live in
[`README.md`](README.md).

| Constant | Legacy key | Canonical `scale` key | Dossier |
| -------- | ---------- | --------------------- | ------- |
| `FeatureFlags.CorePersonalization` | `core.personalization` | `ops.personalization.module.enabled` | [dossier](ops.personalization.module.enabled/index.md) |
| `FeatureFlags.CoreBidHistory` | `core.bid_history` | `ops.analytics.bid_history.enabled` | [dossier](ops.analytics.bid_history.enabled/index.md) |
| `FeatureFlags.CoreParityMetrics` | `core.parity_metrics` | `ops.diagnostics.parity_metrics.enabled` | — |
| `FeatureFlags.MobileBackgroundPolling` | `mobile.background_polling` | `ops.mobile.background_polling.enabled` | — |
| `FeatureFlags.PlatformApiV1` | `platform.api_v1` | `ops.platform_api.v1.enabled` | [dossier](ops.platform_api.v1.enabled/index.md) |
| `FeatureFlags.TelegramBotDelivery` | `telegram.bot_delivery` | `ops.telegram.delivery.enabled` | — |
| `FeatureFlags.TelegramNewSignups` | `telegram.new_signups` | `ops.telegram.signups.enabled` | — |
| `FeatureFlags.TelegramDigestBatching` | `telegram.digest_batching` | `rel.telegram.delivery.digest_batching` | — |
| `FeatureFlags.TelegramWebhookMode` | `telegram.webhook_mode` | `rel.telegram.transport.webhook_mode` | — |
| `FeatureFlags.TelegramSavedQueries` | `telegram.saved_queries` | `rel.telegram.queries.saved_queries` | — |

Legacy aliases are removed one release cycle after every host ships
canonical-key builds (see the ADR's two-step migration).

## Data Safety Rule

**Data is never what you turn off.** Toggling a flag off disables feature
behavior/surfaces only — never drop database tables, columns, or persisted
user data. Schema changes remain separate expand/contract migrations.
