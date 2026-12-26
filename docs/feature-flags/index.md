# Feature Flags (`lite` tier)

This repository uses lightweight `/ff` (`lite`-tier) feature flag support in
`MostaqlK.Core.FeatureFlags`.
All declared features are **UP (`true`) by default** across every surface
(`MauiDesktop`, `MauiAndroid`, `MauiIos`, `AdminWeb`, `TelegramBot`) — except
the two `release`-type Telegram flags below, which ship dark (`false`) until
their phase lands.

## Registry

| Key                         | Constant                               | Default | Owner    | Type    | Review By  | Scope                                                                                                         |
| --------------------------- | -------------------------------------- | ------- | -------- | ------- | ---------- | ------------------------------------------------------------------------------------------------------------- |
| `core.personalization`      | `FeatureFlags.CorePersonalization`     | `true`  | platform | ops     | 2027-06-01 | Profile & personalization features                                                                            |
| `core.bid_history`          | `FeatureFlags.CoreBidHistory`          | `true`  | platform | ops     | 2027-06-01 | Bid history & competitor analysis                                                                             |
| `core.parity_metrics`       | `FeatureFlags.CoreParityMetrics`       | `true`  | platform | ops     | 2027-06-01 | Passive parity/drift metrics observer                                                                         |
| `mobile.background_polling` | `FeatureFlags.MobileBackgroundPolling` | `true`  | mobile   | ops     | 2027-06-01 | Kill switch for mobile background polling (`specialUse` FGS / `JobScheduler` / `BGAppRefreshTask`)            |
| `platform.api_v1`           | `FeatureFlags.PlatformApiV1`           | `true`  | admin    | ops     | 2027-06-01 | Platform API v1 group kill switch — OFF returns `404` RFC 9457 (never `403`)                                  |
| `telegram.bot_delivery`     | `FeatureFlags.TelegramBotDelivery`     | `true`  | telegram | ops     | 2027-06-01 | Bot send chokepoint — OFF: sync + ledger continue, 0 messages sent                                            |
| `telegram.new_signups`      | `FeatureFlags.TelegramNewSignups`      | `true`  | telegram | ops     | 2027-06-01 | `/start` for unknown chats — OFF: `TG-008` paused notice; active subscribers unaffected                       |
| `telegram.digest_batching`  | `FeatureFlags.TelegramDigestBatching`  | `false` | telegram | release | 2027-06-01 | Declared, consumer deferred — digest burst collapsing not yet implemented                                     |
| `telegram.webhook_mode`     | `FeatureFlags.TelegramWebhookMode`     | `false` | telegram | release | 2027-06-01 | Declared, consumer deferred — signed webhook transport lands in a later phase                                 |
| `telegram.saved_queries`    | `FeatureFlags.TelegramSavedQueries`    | `false` | telegram | release | 2027-06-01 | `/filter` saved-search registration + per-query feed sync/alerts — ships dark until the live lane is verified |

## Evaluation & Overrides

`FeatureFlagEvaluator.IsEnabled(flagKey)` resolves flags in this order:

1. **Runtime overrides** (`runtimeOverrides` dictionary passed to
   `FeatureFlagEvaluator`).
2. **Environment variable** named `MOSTAQLK_FF_<FLAG_KEY>` where `.` and `-`
   become `_` and letters are uppercased:
   - `core.personalization` → `MOSTAQLK_FF_CORE_PERSONALIZATION`
   - `core.bid_history` → `MOSTAQLK_FF_CORE_BID_HISTORY`
   - `core.parity_metrics` → `MOSTAQLK_FF_CORE_PARITY_METRICS`
   - `mobile.background_polling` → `MOSTAQLK_FF_MOBILE_BACKGROUND_POLLING`
   - `platform.api_v1` → `MOSTAQLK_FF_PLATFORM_API_V1`
   - `telegram.bot_delivery` → `MOSTAQLK_FF_TELEGRAM_BOT_DELIVERY`
   - `telegram.new_signups` → `MOSTAQLK_FF_TELEGRAM_NEW_SIGNUPS`
   - `telegram.digest_batching` → `MOSTAQLK_FF_TELEGRAM_DIGEST_BATCHING`
   - `telegram.webhook_mode` → `MOSTAQLK_FF_TELEGRAM_WEBHOOK_MODE`
   - `telegram.saved_queries` → `MOSTAQLK_FF_TELEGRAM_SAVED_QUERIES`
   - Accepted values (case-insensitive): `true`, `1`, `on` (enabled) and
     `false`, `0`, `off` (disabled). Malformed values are ignored and fall
     through.
3. **Global settings repository** (`ISettingsRepository.ContainsGlobal` /
   `GetGlobal`) using key `ff_<flag_key>` with `.` and `-` replaced by `_` and
   lowercased:
   - `core.personalization` → `ff_core_personalization`
   - `core.bid_history` → `ff_core_bid_history`
   - `core.parity_metrics` → `ff_core_parity_metrics`
   - `mobile.background_polling` → `ff_mobile_background_polling`
   - `platform.api_v1` → `ff_platform_api_v1`
   - `telegram.bot_delivery` → `ff_telegram_bot_delivery`
   - `telegram.new_signups` → `ff_telegram_new_signups`
   - `telegram.digest_batching` → `ff_telegram_digest_batching`
   - `telegram.webhook_mode` → `ff_telegram_webhook_mode`
   - `telegram.saved_queries` → `ff_telegram_saved_queries`
   - Provider exceptions fall back to the safe default.
4. **Built-in defaults** (`FeatureFlags.Defaults`): `true` for declared flags,
   `false` for unknown flags.

## Data Safety Rule

**Data is never what you turn off.** Toggling a flag off disables feature
behavior/surfaces only — never drop database tables, columns, or persisted user
data when a flag is switched off. Schema changes remain separate
expand/contract migrations.
