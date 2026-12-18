# Feature Flags (`lite` tier)

This repository uses lightweight `/ff` (`lite`-tier) feature flag support in `MostaqlK.Core.FeatureFlags`.
All declared features are **UP (`true`) by default** across every surface (`MauiDesktop`, `MauiAndroid`, `MauiIos`, `AdminWeb`).

## Registry

| Key | Constant | Default | Owner | Type | Review By | Scope |
|---|---|---|---|---|---|---|
| `core.personalization` | `FeatureFlags.CorePersonalization` | `true` | platform | ops | 2027-06-01 | Profile & personalization features |
| `core.bid_history` | `FeatureFlags.CoreBidHistory` | `true` | platform | ops | 2027-06-01 | Bid history & competitor analysis |
| `core.parity_metrics` | `FeatureFlags.CoreParityMetrics` | `true` | platform | ops | 2027-06-01 | Passive parity/drift metrics observer |
| `mobile.background_polling` | `FeatureFlags.MobileBackgroundPolling` | `true` | mobile | ops | 2027-06-01 | Kill switch for mobile background polling (`specialUse` FGS / `JobScheduler` / `BGAppRefreshTask`) |

## Evaluation & Overrides

`FeatureFlagEvaluator.IsEnabled(flagKey)` resolves flags in this order:

1. **Runtime overrides** (`runtimeOverrides` dictionary passed to `FeatureFlagEvaluator`).
2. **Environment variable** named `MOSTAQLK_FF_<FLAG_KEY>` where `.` and `-` become `_` and letters are uppercased:
   - `core.personalization` → `MOSTAQLK_FF_CORE_PERSONALIZATION`
   - `core.bid_history` → `MOSTAQLK_FF_CORE_BID_HISTORY`
   - `core.parity_metrics` → `MOSTAQLK_FF_CORE_PARITY_METRICS`
   - `mobile.background_polling` → `MOSTAQLK_FF_MOBILE_BACKGROUND_POLLING`
   - Accepted values (case-insensitive): `true`, `1`, `on` (enabled) and `false`, `0`, `off` (disabled). Malformed values are ignored and fall through.
3. **Global settings repository** (`ISettingsRepository.ContainsGlobal` / `GetGlobal`) using key `ff_<flag_key>` with `.` and `-` replaced by `_` and lowercased:
   - `core.personalization` → `ff_core_personalization`
   - `core.bid_history` → `ff_core_bid_history`
   - `core.parity_metrics` → `ff_core_parity_metrics`
   - `mobile.background_polling` → `ff_mobile_background_polling`
   - Provider exceptions fall back to the safe default.
4. **Built-in defaults** (`FeatureFlags.Defaults`): `true` for declared flags, `false` for unknown flags.

## Data Safety Rule

**Data is never what you turn off.** Toggling a flag off disables feature behavior/surfaces only — never drop database tables, columns, or persisted user data when a flag is switched off. Schema changes remain separate expand/contract migrations.
