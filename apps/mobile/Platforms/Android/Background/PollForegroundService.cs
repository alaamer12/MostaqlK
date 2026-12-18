using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core.Platform;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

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
    private static string ChannelId => $"{ChannelIdentity.AppName}.poll";
    private static string ChannelName => $"{ChannelIdentity.AppName} — مراقبة المشاريع";

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        EnsureNotificationChannel();
        var notification = BuildNotification();
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            // The typed overload is API 29+; the manifest's foregroundServiceType="dataSync"
            // covers the permission check on API 34+.
            StartForeground(NotificationId, notification, ForegroundService.TypeDataSync);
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
        InteractionLogger.Mark(PlainString.From("PollForegroundService.OnTimeout"), PlainString.From("API34"), new { startId });
        StopSelf(startId);
    }

    /// <summary>
    /// Stops the <c>dataSync</c> foreground service gracefully when Android 15 (API 35+) hits its
    /// 6-hour daily quota timeout, preventing a fatal system crash.
    /// </summary>
    [SupportedOSPlatform("android35.0")]
    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        InteractionLogger.Mark(PlainString.From("PollForegroundService.OnTimeout"), PlainString.From("API35"), new { startId, fgsType = fgsType.ToString() });
        StopSelf(startId);
    }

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
            if (!HasAnyPollablePipeline(IPlatformApplication.Current?.Services))
            {
                return;
            }

            var intent = new Intent(context, typeof(PollForegroundService));
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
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
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
        {
            return;
        }

        var manager = GetSystemService(NotificationService)?.JavaCast<NotificationManager>();
        manager?.CreateNotificationChannel(
            new NotificationChannel(ChannelId, ChannelName, NotificationImportance.Low));
    }

    private Notification BuildNotification()
    {
        var pendingFlags = PendingIntentFlags.UpdateCurrent;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            pendingFlags |= PendingIntentFlags.Immutable;
        }

        var openApp = PendingIntent.GetActivity(
            this,
            0,
            new Intent(this, typeof(MainActivity)),
            pendingFlags);

        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        return builder
            .SetContentTitle(ChannelName)
            .SetContentText("الفحص الدوري يعمل في الخلفية")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetOngoing(true)
            .SetContentIntent(openApp)
            .Build();
    }
}
