# Settings, Feature Flags & Extensibility Architecture

> Open/Closed configuration catalogs, System vs. Per-Platform vs. Host-Surface
> scoping, atomic container persistence, frame-decoupled writes, and
> `scale`-tier feature flags.
> Catalog mirror:
> [`../reference/configuration-reference.md`](../reference/configuration-reference.md)
> · Feature flags: [`../feature-flags/index.md`](../feature-flags/index.md) ·
> Contracts:
> [`settings_catalog_authority.md`](../contract/settings_catalog_authority.md)
> &
> [`settings_container_persistence.md`](../contract/settings_container_persistence.md).
> Cross-references:
> [`cross-platform-architecture.md`](cross-platform-architecture.md) ·
> [`seams-architecture.md`](seams-architecture.md) ·
> [`gates-architecture.md`](gates-architecture.md).

---

## 1. Open/Closed Growth Gate (4 Extension Tests)

Settings and source extensions use declarative descriptors
(`SettingsCatalog.Builtin`, `ISourceSettingsContribution`, `FeatureFlags`) so
growth requires zero switches in shared logic:

1. **Add a setting item:** Declare one `SettingsKeys` constant + one
   `SettingsDescriptor` in `SettingsCatalog.Builtin` (plus one row in
   `configuration-reference.md`). Shared persistence and routing work
   automatically.
2. **Add a source module:** Implement `ISourceModule` +
   `ISourceSettingsContribution` in `sources/MostaqlK.Sources.<Site>/`.
   `ScopedSettings` creates container `"<site>"` with zero core edits.
3. **Add a setting shape:** Add a typed descriptor + UI row template mapping in
   `SettingsRow` without touching persistence containers.
4. **Add a host/surface scope:** Register a `Platform`/`Surface` filter in
   `LayerResolver` / `SettingsCatalog.Compose(...)` so host-specific settings
   (e.g. Desktop close-to-tray) are cleanly omitted on sibling hosts
   (`apps/mobile`).

---

## 2. Two-Band Model + Host Surface Filtering

Settings are partitioned by `SettingsDescriptor.Scope` and routed exclusively
through
[`ScopedSettings`](../../capabilities/MostaqlK.Capabilities/Core/Sources/ScopedSettings.cs):

- **System Band (container `""`):** Shared behavior (`poll_interval_seconds`,
  `safe_requests`, `max_concurrent_detail_fetches`, `notification_grouping_*`,
  `remember_last_source`, `is_dark_mode`, `settings_disabled_platforms`,
  `mostaqlk-source`), host-filtered keys (`startup_enabled` and
  `close_behavior_*` on Desktop; `settings_mobile_sync_mode` (`MobileSyncMode`:
  `LocalStandalone` / `CloudPush`, `OnlyForSurface = Mobile`, gated by
  `rel.mobile.cloud_push_mode.enabled`); and
  `settings_admin_ingestion_concurrency` (`AdminIngestionIoConcurrency`,
  `OnlyForSurface = AdminWeb`, `1..16`, default `8`, decoupled from
  `HangfireWorkerCount` `1..4` per `ADR-0024` Q2)).
- **Secret Exclusion Rule (`DevicePushToken` & Credentials):** Cloud Push
  tokens (`DevicePushToken`, whose `ToString()` unconditionally returns
  `"[REDACTED]"`) and Platform API keys are **strictly excluded from
  `SettingsCatalog` and `preferences.dat`** — they persist exclusively through
  `ISecretProtector` (Android Keystore / iOS Keychain / Windows DPAPI).
- **Per-Platform Band (container `"<source_id>"`):** Source-scoped settings
  (`max_requests_per_minute`, `query_params`, `include_assets`,
  `enable_source_notifications`, and contributed site keys).
- **Host-Surface & Multi-Axis Bounds:** `SettingsCatalog.Compose`
  resolves `LayerResolver` over `Source` + `Channel` + `Surface` for
  visibility, and every bounded numeric setting is additionally clamped by
  `EffectiveConfigResolver` (see
  [`access-and-configuration-bounds.md`](access-and-configuration-bounds.md))
  across six ordered layers — System safety, Source tolerance
  (`ISourceDescriptor` ceilings), Surface host envelope
  (`ISurfaceConfigEnvelope`), Channel × Environment, Plan entitlement, and
  the stored User value — returning `EffectiveNumericResolution` with exact
  `LimitingLayer`/`ConfigClampOutcome` provenance. Host-specific settings
  (e.g. Desktop close-to-tray) stay omitted on sibling hosts via the
  `OnlyForSurface` axis.
- **1:1 Mirror Gate:** `ParserTests` checks every call-site scope against
  `SettingsCatalog` and asserts 1:1 parity with
  [`configuration-reference.md`](../reference/configuration-reference.md).

---

## 3. Atomic Persistence, Frame Decoupling & Authority Propagation

1. **Atomic Container Storage
   ([`FilePreferences`](../../packages/MostaqlK.Maui.Shared/Core/Platform/FilePreferences.cs)):**
   Copy-on-write JSON persistence to `Settings/preferences.dat` (temp file +
   atomic replace), corrupt-file preservation (refuses destructive overwrite),
   and transient-lock retry.
   - *Wave-2 Scope Fix:* Restrict `FilePreferences.Install()` reflection hook
     on `Microsoft.Maui.Storage.Preferences` to unpackaged Windows
     (`apps/desktop` Windows host), where `ApplicationData.Current` fails
     (`0x80004002`), rather than running reflection unconditionally on Mobile.
2. **Frame-Decoupled Async Queue
   ([`DeferredPreferences`](../../packages/MostaqlK.Foundation/Core/Platform/DeferredPreferences.cs)):**
   Last-wins ordered async queue keeps disk/DB writes off UI click handlers and
   drains cleanly on Save and shutdown.
3. **Live Authority (`IAuthorityBus`):** Saving settings or toggling
   `PlatformEnablement` publishes `SourceEnablementChanged` /
   `NotificationPolicyChanged` / `FeatureFlagOverridden` / `FlowPolicyChanged` /
   `MobileSyncModeChanged` onto `IAuthorityBus` (removing `SettingsViewModel`'s
   direct pipeline/rate-limiter injections per
   [`seams-architecture.md`](seams-architecture.md) §6).

---

## 4. `scale`-Tier Feature Flags (`Core/FeatureFlags/` + tier-owned catalogs)

- **Registry:** Canonical `scale` keys live in the owning tier's flag catalog
  (`MostaqlKFlags` in `capabilities/`, `MobileFlags`/`AdminFlags`/`TelegramFlags`
  in their apps) and are mirrored in the machine-managed
  [`../feature-flags/README.md`](../feature-flags/README.md) registry
  (`ff.config.json` tier `scale`). `MostaqlK.Foundation` holds only the
  domain-pure engine (`FlagRuleEngine`, `FlagEvaluationContext`,
  `FlagTargetingRule`, `IFeatureFlagSource`, and the Access Vessel in
  `Core/Access/`) — zero product flag names. **`/ff` is Tier 10
  (`FeatureFlagSoul`) inside the Access Vessel**: flags answer "is this code
  live?" only — pricing plans, quotas, and RBAC permissions MUST NOT be
  stored in flags (they belong to Tiers 20/50/60 souls; see
  [`access-and-configuration-bounds.md`](access-and-configuration-bounds.md)).
- **Precedence (single chain, evaluated once per request/tick):** ancestor
  ceiling → `IAuthorityBus` override → `MOSTAQLK_FF_<KEY>` env var (canonical
  key, then legacy alias during migration) → `IFeatureFlagSource`
  (settings → admin 3NF authority → remote snapshot cache) →
  `FlagTargetingRule[]` → compiled `SafeDefault` (`true` for `ops`, `false`
  for `release`/`experiment`/`permission`).
- **Offline resilience:** `LocalFlagSnapshotCache` persists the last evaluated
  snapshot atomically (temp+replace) with TTL, stale-fallback for `ops`,
  `304`-only timestamp refresh, and corrupt-file preservation.
- **Data Safety:** Toggling a flag off disables surfaces/behaviors only — never
  drops tables or deletes user data. `FeatureFlagGate` bans raw
  `"MOSTAQLK_FF_"` or literal `IsEnabled("...")` bypasses, and the new
  `FacadeBoundaryGate` (G10) bans direct evaluator calls outside domain
  facades.
