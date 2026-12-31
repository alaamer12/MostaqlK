using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// Mobile background polling distribution track.
/// Both tracks keep each mobile device's local SQLite database completely independent from Desktop.
/// </summary>
public enum MobileBackgroundMode
{
    /// <summary>
    /// Active default for sideloaded personal Android builds: uses a <c>specialUse</c>
    /// foreground service with a silent ongoing notification, explicit Stop action, and
    /// contextual battery-optimization exemption request (no 6-hour OS timeout).
    /// </summary>
    SideloadPersistent = 0,

    /// <summary>
    /// Store-compliant track for Google Play and iOS App Store releases: uses OS-scheduled
    /// periodic wakes (<c>JobScheduler</c> 15-min floor on Android, <c>BGAppRefreshTask</c> on iOS)
    /// paired with the <see cref="IPushWakeHandler"/> seam for future FCM/APNs real-time pushes.
    /// </summary>
    StoreCompliant = 1,
}

/// <summary>
/// Honest OS-level feature capability truth for mobile background polling (<c>/fc</c>).
/// Drives settings UI visibility and prevents dead controls or misleading promises on iOS.
/// </summary>
public sealed record MobileBackgroundCapabilities(
    PlainBool SupportsPersistentService,
    PlainBool SupportsBatteryExemption,
    PlainBool SupportsModeSwitching,
    NonEmptyString? UnsupportedReasonAr = null)
{
    /// <summary>Capabilities reported on Android (supports both sideload persistent and store periodic modes).</summary>
    public static readonly MobileBackgroundCapabilities Android = new(
        SupportsPersistentService: PlainBool.True,
        SupportsBatteryExemption: PlainBool.True,
        SupportsModeSwitching: PlainBool.True);

    /// <summary>Capabilities reported on iOS (OS prohibits persistent foreground services and battery exemption prompts).</summary>
    public static readonly MobileBackgroundCapabilities Ios = new(
        SupportsPersistentService: PlainBool.False,
        SupportsBatteryExemption: PlainBool.False,
        SupportsModeSwitching: PlainBool.False,
        UnsupportedReasonAr: NonEmptyString.From(PlainString.From(
            "نظام iOS لا يسمح بخدمات مراقبة مستمرة في الخلفية؛ يعمل التطبيق بوضع التحديث الدوري المتوافق مع المتجر.")));
}

/// <summary>
/// Platform-agnostic contract controlling mobile background polling across both the
/// <see cref="MobileBackgroundMode.SideloadPersistent"/> and <see cref="MobileBackgroundMode.StoreCompliant"/> tracks.
/// </summary>
public interface IMobileBackgroundPollController
{
    /// <summary>The currently active background polling mode for this device and host.</summary>
    public MobileBackgroundMode ActiveMode { get; }

    /// <summary>OS capability matrix reported honestly by the current platform host.</summary>
    public MobileBackgroundCapabilities Capabilities { get; }

    /// <summary>True when the OS currently exempts this app from battery optimization throttling (always true where inapplicable).</summary>
    public PlainBool IsBatteryOptimizationIgnored { get; }

    /// <summary>True when the user explicitly stopped polling from the notification Stop action or settings UI.</summary>
    public PlainBool IsUserStopped { get; }

    /// <summary>Switches the active background polling mode, persists it, and reconciles OS state.</summary>
    public Result<PlainBool> SetMode(MobileBackgroundMode mode);

    /// <summary>Reconciles OS background execution (foreground service or periodic job) with current feature flag, pipeline enablement, and pause state.</summary>
    public Result<PlainBool> EnsureSynced();

    /// <summary>Stops any active background polling service or cancels scheduled periodic jobs.</summary>
    public Result<PlainBool> Stop();

    /// <summary>
    /// Contextually opens the OS battery-optimization exemption prompt when supported and applicable.
    /// Must never be invoked on cold launch.
    /// </summary>
    public Task<Result<PlainBool>> RequestBatteryOptimizationExemptionAsync();
}

/// <summary>
/// OS notification-permission capability. Android 13+ requires the runtime
/// <c>POST_NOTIFICATIONS</c> grant; iOS requires <c>UNUserNotificationCenter</c> authorization.
/// Requests must only happen at contextual moments (post-onboarding, enabling polling or
/// notifications) — never blindly at cold launch.
/// </summary>
public interface INotificationPermissionService
{
    /// <summary>Best-known current grant state (cheap, may be stale on iOS until next check).</summary>
    public PlainBool IsGranted { get; }

    /// <summary>Prompts the OS permission UI when undetermined; returns the resulting grant.</summary>
    public Task<PlainBool> RequestAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Seam for the Store real-time track: handles compact wake payloads pushed by an off-device
/// watcher over FCM HTTP v1 (Android) or APNs HTTP/2 (iOS) without coupling shared code to vendor SDKs.
/// </summary>
public interface IPushWakeHandler
{
    /// <summary>Processes a remote wake payload for a single typed source and triggers local refresh or notification.</summary>
    public Task<Result<PlainBool>> HandlePushWakeAsync(SourceId sourceId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Formal device push-token registration lifecycle state machine (<c>ADR-0024</c> §4.3).
/// </summary>
public enum PushRegistrationState
{
    /// <summary>No local or server-bound push token exists.</summary>
    Unregistered = 0,

    /// <summary>OS issued a token locally; awaiting authenticated server bind.</summary>
    RegisteredLocal = 1,

    /// <summary>Token is actively bound to the current account on the Admin server.</summary>
    ActiveBound = 2,

    /// <summary>Revocation in progress (or queued in <c>mobile_offline_outbox</c> while offline).</summary>
    Revoking = 3,

    /// <summary>Server pruned token after FCM <c>UNREGISTERED</c> or APNs <c>410 Gone</c>.</summary>
    PrunedStale = 4,
}

/// <summary>
/// Sealed vendor/OS seam for push-token registration, rotation, and atomic logout revocation (<c>FLW-W05</c>).
/// Vendor SDK imports are strictly confined to <c>PushAdapter.Android.cs</c> and <c>PushAdapter.iOS.cs</c>.
/// </summary>
public interface IPushRegistrationService
{
    /// <summary>Current registration lifecycle state.</summary>
    public PushRegistrationState State { get; }

    /// <summary>Active redacted push token, if registered locally or bound.</summary>
    public DevicePushToken? CurrentToken { get; }

    /// <summary>Obtains and binds the OS device push token to the current session.</summary>
    public Task<Result<DevicePushToken>> RegisterAsync(CancellationToken cancellationToken = default);

    /// <summary>Handles OS-initiated push-token rotation atomically.</summary>
    public Task<Result<PlainBool>> HandleTokenRotatedAsync(DevicePushToken newToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically revokes the device push token (queueing into <c>mobile_offline_outbox</c> when offline),
    /// cancels delivered OS notifications, and resets app badge count to <c>0</c>.
    /// </summary>
    public Task<Result<PlainBool>> RevokeOnLogoutAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Declarative Mobile sync transport plugin selected at runtime by <see cref="IMobileSyncModeCoordinator"/>.
/// </summary>
public interface IMobileSyncTransportPlugin
{
    /// <summary>The orthogonal sync mode implemented by this plugin.</summary>
    public MobileSyncMode Mode { get; }

    /// <summary>Starts or attaches this delivery mode.</summary>
    public Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops or detaches this delivery mode without discarding cached local rows.</summary>
    public Task<Result<PlainBool>> StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs one manual or wake-driven sync pass under this mode.</summary>
    public Task<Result<PlainBool>> TriggerSyncAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Coordinates orthogonal Mobile data-delivery modes (<see cref="MobileSyncMode.LocalStandalone"/>
/// vs. <see cref="MobileSyncMode.CloudPush"/>) independently of <see cref="MobileBackgroundMode"/>.
/// Never silently falls back from <see cref="MobileSyncMode.CloudPush"/> to local scraping.
/// </summary>
public interface IMobileSyncModeCoordinator
{
    /// <summary>Currently active orthogonal data-delivery mode.</summary>
    public MobileSyncMode ActiveMode { get; }

    /// <summary>Whether <see cref="MobileSyncMode.CloudPush"/> is currently gated ON via feature flag.</summary>
    public PlainBool IsCloudPushAvailable { get; }

    /// <summary>True when <see cref="MobileSyncMode.CloudPush"/> is active and the cloud backend is unreachable.</summary>
    public PlainBool IsCloudUnreachable { get; }

    /// <summary>Optional localization key describing the current sync state (e.g. <c>mobile.sync.cloud_offline</c>).</summary>
    public NonEmptyString? StatusMessageKey { get; }

    /// <summary>Switches between <see cref="MobileSyncMode.LocalStandalone"/> and <see cref="MobileSyncMode.CloudPush"/> live.</summary>
    public Task<Result<PlainBool>> SwitchModeAsync(MobileSyncMode nextMode, CancellationToken cancellationToken = default);

    /// <summary>Runs an explicit user-requested temporary local scan while remaining in <see cref="MobileSyncMode.CloudPush"/>.</summary>
    public Task<Result<PlainBool>> TriggerManualLocalScanAsync(CancellationToken cancellationToken = default);

    /// <summary>Updates cloud reachability state non-silently without switching modes or draining battery.</summary>
    public void ReportCloudReachability(PlainBool isReachable);
}

/// <summary>
/// Default background strategy selection for the mobile host.
/// </summary>
public static class MobileBackgroundDefaults
{
    /// <summary>
    /// Active default on Android: <see cref="MobileBackgroundMode.SideloadPersistent"/>.
    /// Switch to <see cref="MobileBackgroundMode.StoreCompliant"/> for Google Play store builds.
    /// </summary>
    public const MobileBackgroundMode DefaultAndroidMode = MobileBackgroundMode.SideloadPersistent;
}
