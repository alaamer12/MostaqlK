using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Per-source settings access. Reads fall back to the legacy flat (global) key so
/// existing installs keep their values untouched, and migrate lazily on first write.
/// Implementation wraps FilePreferences containers (sharedName = descriptor's
/// SettingsContainerId).
/// </summary>
public interface ISettingsRepository
{
    public T Get<T>(SourceId source, SettingKey key, T fallback);

    public void Set<T>(SourceId source, SettingKey key, T value);

    /// <summary>
    /// True when a value exists for <paramref name="key"/> for this source — either under the
    /// namespaced container or as a legacy flat key. Callers that must distinguish "unset" from
    /// "set to the type's default" (e.g. the tri-state dark-mode theme seed) need this rather than
    /// inferring from <see cref="Get{T}"/>'s fallback.
    /// </summary>
    public PlainBool Contains(SourceId source, SettingKey key);

    /// <summary>Global (not per-source) access — dark mode, startup, etc.</summary>
    public T GetGlobal<T>(SettingKey key, T fallback);

    public void SetGlobal<T>(SettingKey key, T value);

    /// <summary>True when a value exists for this global key in the flat container.</summary>
    public PlainBool ContainsGlobal(SettingKey key);
}

/// <summary>
/// Key names shared between the settings UI and the pipeline. The <c>settings_*</c>
/// values equal the legacy flat Preferences keys so the read-through fallback finds
/// existing installs' data; only their storage location becomes per-source.
/// </summary>
public static class SettingsKeys
{
    private static SettingKey Key(string raw) => SettingKey.From(PlainString.From(raw));

    public static readonly SettingKey PollIntervalSeconds = Key("settings_poll_interval_seconds");
    public static readonly SettingKey MaxRequestsPerMinute = Key("settings_max_requests_per_minute");
    public static readonly SettingKey SafeRequests = Key("settings_safe_requests");
    public static readonly SettingKey QueryParams = Key("settings_query_params");
    public static readonly SettingKey IncludeAssets = Key("settings_include_assets");
    public static readonly SettingKey MaxConcurrentDetailFetches = Key("settings_max_concurrent_detail_fetches");
    public static readonly SettingKey NotificationGroupingEnabled = Key("settings_notification_grouping_enabled");
    public static readonly SettingKey GroupingMode = Key("settings_grouping_mode");
    public static readonly SettingKey GroupingThreshold = Key("settings_grouping_threshold");
    /// <summary>Per-source: whether this platform emits new-project notifications. v3 mockup's
    /// "تنبيهات هذه المنصة" row; persisted through the namespaced container (contract §4/§9).</summary>
    public static readonly SettingKey EnableSourceNotifications = Key("settings_enable_source_notifications");

    /// <summary>
    /// App-behavior keys. NOT the authority on which container a key uses — since the System/Platform
    /// split that is <see cref="SettingsDescriptor.Scope"/>, declared per row in
    /// <c>Features/Settings/SettingsCatalog.Builtin.cs</c> and enforced at every call site by
    /// <c>Core/Sources/ScopedSettings.cs</c> (plus the ParserTests lint that compares call sites to the
    /// catalog). This grouping is a reading aid and is allowed to go stale; the catalog cannot.
    /// </summary>
    public static readonly SettingKey IsDarkMode = Key("settings_is_dark_mode");
    public static readonly SettingKey StartupEnabled = Key("settings_startup_enabled");
    /// <summary>Global: id of the source the UI projects (v3 morph); absent ⇒ default source.</summary>
    public static readonly SettingKey ActiveSource = Key("mostaqlk-source");
    public static readonly SettingKey IsPollingActive = Key("settings_is_polling_active");
    /// <summary>Global: "تذكر آخر منصة مفتوحة" — when true (the default) the app restores the
    /// remembered <see cref="ActiveSource"/> on next launch. The startup-restore consumer is wired
    /// outside the settings page; this VM only exposes the persisted flag cleanly.</summary>
    public static readonly SettingKey RememberLastSource = Key("settings_remember_last_source");

    /// <summary>Global: comma-separated ids of the platforms the user SWITCHED OFF. Absent/empty means
    /// every registered platform is enabled, which is what makes a newly added source on-by-default
    /// and an id left behind by a removed source inert. Owned by <see cref="PlatformEnablement"/>:
    /// the at-least-one-enabled invariant is a property of this set, so it is written as one value.</summary>
    public static readonly SettingKey DisabledPlatforms = Key("settings_disabled_platforms");

    /// <summary>Global: whether the user asked the close dialog's "remember my choice" box to stick.
    /// Owned here (not as a private constant inside the service) because the settings catalog renders
    /// and edits the SAME key the window-closing path reads.</summary>
    public static readonly SettingKey CloseBehaviorRemembered = Key("close_behavior_remembered");

    /// <summary>Global: the remembered <c>CloseAction</c> name ("MinimizeToTray" / "Exit").</summary>
    public static readonly SettingKey CloseBehaviorAction = Key("close_behavior_action");

    /// <summary>Global: persisted mobile background polling mode (<c>SideloadPersistent</c> / <c>StoreCompliant</c>).</summary>
    public static readonly SettingKey MobileBackgroundMode = Key("mobile_background_mode");

    /// <summary>Global: true when the user explicitly tapped Stop on the mobile persistent polling notification.</summary>
    public static readonly SettingKey MobileBackgroundUserStopped = Key("mobile_background_user_stopped");

    /// <summary>Global (Mobile only): orthogonal data-delivery mode (<c>LocalStandalone</c> / <c>CloudPush</c>).</summary>
    public static readonly SettingKey MobileSyncMode = Key("settings_mobile_sync_mode");

    /// <summary>Global (Admin only): decoupled ingestion I/O concurrency ceiling (<c>1..16</c>, default <c>8</c>; ADR-0024 Q2).</summary>
    public static readonly SettingKey AdminIngestionIoConcurrency = Key("settings_admin_ingestion_concurrency");

    /// <summary>
    /// Global: newline-joined list of the last 8 search terms (mobile SearchPage recents). Internal
    /// key — deliberately absent from <c>SettingsCatalog.Builtin</c> like the other app-internal keys
    /// above; it is UI state, not a user-facing setting row.
    /// </summary>
    public static readonly SettingKey RecentSearchQueries = Key("settings_recent_search_queries");
}
