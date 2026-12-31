using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Platforms.Android;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;
using MostaqlK.Features.Flags;

namespace MostaqlK.Background;

/// <summary>
/// Android keep-alive for the feed poll loop (mobile-requirements "Background Execution /
/// Persistent Polling"). The desktop equivalent is the tray host keeping the process alive
/// indefinitely; on Android the OS suspends a backgrounded process and the in-process
/// <see cref="IPollService"/> loop dies with it. This foreground service pins the process at
/// foreground priority so the SAME managed loop keeps ticking — the service deliberately does
/// NOT poll itself (a second cadence would double the request rate; the loop already honors
/// pause / platform-disabled / interval settings).
///
/// Declared in AndroidManifest.xml (not via [Service]) so the foregroundServiceType and
/// permissions live in one reviewable place. Started once from <see cref="App.EnsurePipelineStarted"/>
/// when any source pipeline is pollable; Sticky restart brings it back if the system kills the
/// service, and a headless wake re-arms the orchestrator and notification readiness.
/// </summary>
[Register(nameof(MostaqlK) + "." + nameof(Background) + "." + nameof(PollForegroundService))]
public class PollForegroundService : Service
{
    private const int NotificationId = 0x4D4F5F50; // "MOST_P" — stable arbitrary id
    private const int StopActionRequestCode = 1;
    private static int _isRunning;
    private static string ActionStop => AndroidNotificationChannels.StopPollAction;
    private static string ChannelId => AndroidNotificationChannels.MonitoringChannelId;
    private static string ChannelName => AndroidNotificationChannels.MonitoringChannelName;

    public override IBinder? OnBind(Intent? intent) => null;

    [ErrorOutcome(ErrorOutcome.Handled, Label = "User-stop persistence failure logged without crashing StopSelf")]
    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (string.Equals(intent?.Action, ActionStop, StringComparison.Ordinal))
        {
            InteractionLogger.Mark(PlainString.From("PollForegroundService.StoppedByUser"), PlainString.From("A"));
            PersistStoppedByUser();
            StopSelf(startId);
            return StartCommandResult.NotSticky;
        }

        Interlocked.Exchange(ref _isRunning, 1);
        EnsureNotificationChannel();
        var notification = BuildNotification();
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            // SideloadPersistent track: specialUse avoids Android 15's 6-hour dataSync cap.
            StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }

        EnsureHeadlessNotificationReadiness(intent);
        KickCatchUpPoll();
        return StartCommandResult.Sticky;
    }

    /// <summary>
    /// Stops the foreground service gracefully when Android 14+ enforces a foreground-service
    /// execution timeout so the system does not throw <c>ForegroundServiceDidNotStopInTimeException</c>.
    /// </summary>
    [SupportedOSPlatform("android34.0")]
    public override void OnTimeout(int startId)
    {
        HandleTimeoutCheckpoint("API34", startId, fgsType: null);
        StopSelf(startId);
    }

    /// <summary>
    /// Stops the <c>dataSync</c> foreground service gracefully when Android 15 (API 35+) hits its
    /// 6-hour daily quota timeout, checkpointing state and emitting <c>FLW-009</c> to avoid a fatal crash.
    /// </summary>
    [SupportedOSPlatform("android35.0")]
    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        HandleTimeoutCheckpoint("API35", startId, fgsType.ToString());
        StopSelf(startId);
    }

    private static void HandleTimeoutCheckpoint(string apiVariant, int startId, string? fgsType)
    {
        try
        {
            var quotaError = FlowControlErrors.MobileQuotaExhausted(NonEmptyString.From(PlainString.From(apiVariant)));
            InteractionLogger.Mark(
                PlainString.From("PollForegroundService.OnTimeout"),
                PlainString.From(apiVariant),
                new { startId, fgsType, code = quotaError.Code.Value });

            var services = IPlatformApplication.Current?.Services;
            services?.GetService<NotificationGrouper>()?.FlushNow();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.OnTimeoutCheckpoint"), ex);
        }
    }

    public override void OnDestroy()
    {
        Interlocked.Exchange(ref _isRunning, 0);
        base.OnDestroy();
    }

    /// <summary>True while this service instance is running — guards re-entrant EnsureStarted.</summary>
    public static bool IsRunning => Volatile.Read(ref _isRunning) == 1;

    /// <summary>
    /// Starts the keep-alive service once per process when any registered source pipeline is
    /// pollable (not user-paused, platform enabled). Best-effort: a failure here is logged via
    /// <see cref="InteractionLogger.Fault"/> and never crashes startup.
    /// </summary>
    public static void EnsureStarted(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var mobile = services?.GetService<IMobileFeatureFacade>();
            if (mobile is null || !mobile.CanUseBackgroundPolling.Value)
            {
                return;
            }

            if (!HasAnyPollablePipeline(services) || IsRunning)
            {
                return;
            }

            var intent = new Intent(context, typeof(PollForegroundService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.EnsureStarted"), ex);
        }
    }

    /// <summary>
    /// Stops the keep-alive foreground service when polling is paused or disabled across all sources.
    /// </summary>
    public static void StopService(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            context.StopService(new Intent(context, typeof(PollForegroundService)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.StopService"), ex);
        }
    }

    private static void PersistStoppedByUser()
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var settings = services?.GetService<ISettingsRepository>();
            settings?.SetGlobal(SettingsKeys.MobileBackgroundUserStopped, true);
            // The Stop action means "stop polling", not just "stop the service": persist the
            // same flag the Home power button writes so the chrome and future launches agree.
            settings?.SetGlobal(SettingsKeys.IsPollingActive, false);
            var orchestrator = services?.GetService<SourcePipelineOrchestrator>();
            if (orchestrator is not null)
            {
                foreach (var pipeline in orchestrator.All)
                {
                    pipeline.Poll?.SetPaused(PlainBool.True);
                }
            }

            if (services?.GetService<MobileChromeViewModel>() is { } chrome)
            {
                MainThread.BeginInvokeOnMainThread(() => chrome.PollingActive = false);
            }

            services?.GetService<IAuthorityBus>()?.Publish(new PollingStateChanged(PlainBool.False));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.PersistStoppedByUser"), ex);
        }
    }

    private static bool HasAnyPollablePipeline(IServiceProvider? services)
    {
        var orchestrator = services?.GetService<SourcePipelineOrchestrator>();
        if (orchestrator is null)
        {
            return false;
        }

        return orchestrator.All.Any(static pipeline =>
            pipeline.Poll is { IsPaused.Value: false, PlatformEnabled.Value: true });
    }

    private static void EnsureHeadlessNotificationReadiness(Intent? intent)
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var onboarding = services?.GetService<OnboardingStateService>();
            if (onboarding is null || !onboarding.IsCompleted.Value)
            {
                return;
            }

            var isHeadlessWake = intent is null
                || Microsoft.Maui.Controls.Application.Current?.Windows.Count is null or 0;
            if (isHeadlessWake)
            {
                var app = Microsoft.Maui.Controls.Application.Current as App
                    ?? services?.GetService<IApplication>() as App;
                app?.EnsurePipelineStarted();
            }

            var lifecycle = services?.GetService<AppLifecycleService>();
            if (lifecycle is null)
            {
                return;
            }

            if (isHeadlessWake)
            {
                lifecycle.IsInBackground = PlainBool.True;
            }

            if (isHeadlessWake || lifecycle.IsInBackground.Value)
            {
                lifecycle.IsReadyToNotify = PlainBool.True;
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.HeadlessReadiness"), ex);
        }
    }

    /// <summary>
    /// One immediate cycle on service start across every pollable source: covers the gap while
    /// the process was dead (the loop's next scheduled tick could be a full interval away).
    /// </summary>
    private static void KickCatchUpPoll()
    {
        try
        {
            var orchestrator = IPlatformApplication.Current?.Services?.GetService<SourcePipelineOrchestrator>();
            if (orchestrator is null)
            {
                return;
            }

            foreach (var poll in orchestrator.All
                .Select(static pipeline => pipeline.Poll)
                .Where(static poll => poll is { IsPaused.Value: false, PlatformEnabled.Value: true }))
            {
                poll.RequestCheckNow();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollForegroundService.KickCatchUpPoll"), ex);
        }
    }

    private void EnsureNotificationChannel()
    {
        var manager = GetSystemService(NotificationService)?.JavaCast<NotificationManager>();
        if (manager is not null)
        {
            AndroidNotificationChannels.EnsureChannels(manager);
        }
    }

    private Notification BuildNotification()
    {
        var pendingFlags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            pendingFlags |= PendingIntentFlags.Immutable;
        }

        var openApp = PendingIntent.GetActivity(
            this,
            0,
            new Intent(this, typeof(MainActivity)),
            pendingFlags);

        var stopIntent = new Intent(this, typeof(PollForegroundService));
        stopIntent.SetAction(ActionStop);
        var stopPending = PendingIntent.GetService(
            this,
            StopActionRequestCode,
            stopIntent,
            pendingFlags);

        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            builder = new Notification.Builder(this, ChannelId);
        }
        else
        {
#pragma warning disable CA1422 // Legacy parameterless Builder is the only channel-less ctor on API 21-25.
            builder = new Notification.Builder(this);
#pragma warning restore CA1422
        }

        // Resolve by name: the generated Resource designer collides with Maui.Shared's Resource
        // type (CS0436), and GetIdentifier is immune to designer naming conventions.
        var smallIconId = Resources?.GetIdentifier("ic_stat_mostaqlk", "drawable", PackageName) ?? 0;
        if (smallIconId == 0)
        {
            smallIconId = global::Android.Resource.Drawable.IcDialogInfo;
        }

        builder
            .SetContentTitle(ChannelName)
            .SetContentText(AndroidNotificationChannels.MonitoringRunningText)
            .SetSmallIcon(smallIconId)
            .SetOngoing(true)
            .SetContentIntent(openApp);

        var stopIcon = Android.Graphics.Drawables.Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcMenuCloseClearCancel);
        builder.AddAction(new Notification.Action.Builder(stopIcon, AndroidNotificationChannels.MonitoringStopActionLabel, stopPending).Build());

        return builder.Build();
    }
}
