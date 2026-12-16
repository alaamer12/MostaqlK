# Settings Architecture

> Two-band configuration architecture (`system` vs `per-platform`), storage durability, and frame-decoupled writes.
> Authoritative settings catalog mirror: [`../reference/configuration-reference.md`](../reference/configuration-reference.md). Ownership contracts: [`settings_catalog_authority.md`](../contract/settings_catalog_authority.md) & [`settings_container_persistence.md`](../contract/settings_container_persistence.md).

## 1. Two-Band Model (`System` vs `Per-Platform`)

Settings are partitioned strictly by `SettingsDescriptor.Scope` inside `SettingsCatalog.Builtin.cs` and routed exclusively via [`ScopedSettings`](../../capabilities/MostaqlK.Capabilities/Core/Sources/ScopedSettings.cs):

- **System (flat container `""`):** Behavior shared across the application (`poll_interval_seconds`, `safe_requests`, `max_concurrent_detail_fetches`, `notification_grouping_*`, `startup_enabled`, `remember_last_source`, `is_dark_mode`, `close_behavior_*`, `settings_disabled_platforms`, `mostaqlk-source`).
- **Per-Platform (namespaced container `"<source_id>"`):** Site-specific parameters (`max_requests_per_minute`, `query_params`, `include_assets`, `enable_source_notifications`, plus source-contributed settings via `ISourceSettingsContribution`).

Every persisted key is declared in `SettingsKeys`; `ParserTests` verifies call-site scopes against `SettingsCatalog` and verifies [`../reference/configuration-reference.md`](../reference/configuration-reference.md) matches 1:1. `SettingsScopeHarvest` harvests legacy per-platform keys into the flat container once when migrating settings to `system`.

## 2. Persistence & Frame Decoupling

- **`FilePreferences` (`apps/maui/Core/Platform/FilePreferences.cs`):** Copy-on-write JSON persistence to `Settings/preferences.dat` with temp-file + atomic rename, corrupt-file preservation (blocks overwrites rather than wiping settings), and transient-lock retry recovery.
- **`DeferredPreferences` (`packages/MostaqlK.Foundation/Core/Platform/DeferredPreferences.cs`):** Ordered last-wins async write queue keeping disk/DB writes off the UI click and render path, drained cleanly on Settings Save and host teardown.
- **Registry-backed OS startup:** `settings_startup_enabled` reads live OS state (`HKCU\...\CurrentVersion\Run`) via `IStartupService` rather than trusting stale cached booleans.
- **Platform Enablement (`PlatformEnablement`):** Prevents disabling the last enabled source atomically before emitting `SourceEnablementChanged` on `IAuthorityBus`.
