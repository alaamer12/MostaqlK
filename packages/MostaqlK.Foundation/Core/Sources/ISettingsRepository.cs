using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Per-source settings access. Reads fall back to the legacy flat (global) key so
/// existing installs keep their values untouched, and migrate lazily on first write.
/// Implementation wraps FilePreferences containers (sharedName = descriptor's
/// SettingsContainerId).
/// </summary>
public interface ISettingsRepository
{
    public T Get<T>(SourceId source, string key, T fallback);

    public void Set<T>(SourceId source, string key, T value);

    /// <summary>
    /// True when a value exists for <paramref name="key"/> for this source — either under the
    /// namespaced container or as a legacy flat key. Callers that must distinguish "unset" from
    /// "set to the type's default" (e.g. the tri-state dark-mode theme seed) need this rather than
    /// inferring from <see cref="Get{T}"/>'s fallback.
    /// </summary>
    public bool Contains(SourceId source, string key);

    /// <summary>Global (not per-source) access — dark mode, startup, etc.</summary>
    public T GetGlobal<T>(string key, T fallback);

    public void SetGlobal<T>(string key, T value);

    /// <summary>True when a value exists for this global key in the flat container.</summary>
    public bool ContainsGlobal(string key);
}

/// <summary>
/// Key names shared between the settings UI and the pipeline. The <c>settings_*</c>
/// values equal the legacy flat Preferences keys so the read-through fallback finds
/// existing installs' data; only their storage location becomes per-source.
/// </summary>
public static class SettingsKeys
{
    public const string PollIntervalSeconds = "settings_poll_interval_seconds";
    public const string MaxRequestsPerMinute = "settings_max_requests_per_minute";
    public const string SafeRequests = "settings_safe_requests";
    public const string QueryParams = "settings_query_params";
    public const string IncludeAssets = "settings_include_assets";
    public const string MaxConcurrentDetailFetches = "settings_max_concurrent_detail_fetches";
    public const string NotificationGroupingEnabled = "settings_notification_grouping_enabled";
    public const string GroupingMode = "settings_grouping_mode";
    public const string GroupingThreshold = "settings_grouping_threshold";
    /// <summary>Per-source: whether this platform emits new-project notifications. v3 mockup's
    /// "تنبيهات هذه المنصة" row; persisted through the namespaced container (contract §4/§9).</summary>
    public const string EnableSourceNotifications = "settings_enable_source_notifications";

    /// <summary>
    /// App-behavior keys. NOT the authority on which container a key uses — since the System/Platform
    /// split that is <see cref="SettingsDescriptor.Scope"/>, declared per row in
    /// <c>Features/Settings/SettingsCatalog.Builtin.cs</c> and enforced at every call site by
    /// <c>Core/Sources/ScopedSettings.cs</c> (plus the ParserTests lint that compares call sites to the
    /// catalog). This grouping is a reading aid and is allowed to go stale; the catalog cannot.
    /// </summary>
    public const string IsDarkMode = "settings_is_dark_mode";
    public const string StartupEnabled = "settings_startup_enabled";
    /// <summary>Global: id of the source the UI projects (v3 morph); absent ⇒ default source.</summary>
    public const string ActiveSource = "mostaqlk-source";
    public const string IsPollingActive = "settings_is_polling_active";
    /// <summary>Global: "تذكر آخر منصة مفتوحة" — when true (the default) the app restores the
    /// remembered <see cref="ActiveSource"/> on next launch. The startup-restore consumer is wired
    /// outside the settings page; this VM only exposes the persisted flag cleanly.</summary>
    public const string RememberLastSource = "settings_remember_last_source";

    /// <summary>Global: comma-separated ids of the platforms the user SWITCHED OFF. Absent/empty means
    /// every registered platform is enabled, which is what makes a newly added source on-by-default
    /// and an id left behind by a removed source inert. Owned by <see cref="PlatformEnablement"/>:
    /// the at-least-one-enabled invariant is a property of this set, so it is written as one value.</summary>
    public const string DisabledPlatforms = "settings_disabled_platforms";

    /// <summary>Global: whether the user asked the close dialog's "remember my choice" box to stick.
    /// Owned here (not as a private constant inside the service) because the settings catalog renders
    /// and edits the SAME key the window-closing path reads.</summary>
    public const string CloseBehaviorRemembered = "close_behavior_remembered";

    /// <summary>Global: the remembered <c>CloseAction</c> name ("MinimizeToTray" / "Exit").</summary>
    public const string CloseBehaviorAction = "close_behavior_action";
}
