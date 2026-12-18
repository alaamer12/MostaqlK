using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Services.Pipeline;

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
/// permissions live in one reviewable place. Started once from MainApplication.CreateMauiApp when
/// the active pipeline is pollable; Sticky restart brings it back if the system kills the
/// service, and a process restart re-runs MauiProgram → SourcePipelineOrchestrator, so the
/// poll loop resumes on its own.
/// </summary>
[Register(nameof(MostaqlK) + "." + nameof(Background) + "." + nameof(PollForegroundService))]
public class PollForegroundService : Service
{
    private const int NotificationId = 0x4D4F5F50; // "MOST_P" — stable arbitrary id
    private const string ChannelId = "mostaqlk.poll";
    private const string ChannelName = "مراقبة المشاريع";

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

        KickCatchUpPoll();
        return StartCommandResult.Sticky;
    }

    /// <summary>
    /// Starts the keep-alive service once per process, only when the active pipeline is actually
    /// pollable (not user-paused, platform enabled). Called from MainApplication.CreateMauiApp after
    /// the MAUI app (and its DI graph) exists. Best-effort: a failure here must never crash
    /// startup — background polling is an enhancement, not a launch requirement.
    /// </summary>
    public static void EnsureStarted(Context context)
    {
        try
        {
            var poll = IPlatformApplication.Current?.Services?.GetService<IPollService>();
            if (poll is not { IsPaused.Value: false, PlatformEnabled.Value: true })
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
        catch
        {
            // Swallowed deliberately: see the class summary — never break app launch over this.
        }
    }

    /// <summary>
    /// One immediate cycle on service start: covers the gap while the process was dead (the
    /// loop's next scheduled tick could be a full interval away). Gated on the same flags the
    /// loop checks — RequestCheckNow bypasses the pause flag, so the check happens here.
    /// </summary>
    private static void KickCatchUpPoll()
    {
        try
        {
            var poll = IPlatformApplication.Current?.Services?.GetService<IPollService>();
            if (poll is { IsPaused.Value: false, PlatformEnabled.Value: true })
            {
                poll.RequestCheckNow();
            }
        }
        catch
        {
            // A failed kick must never take the foreground service down with it.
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
        var openApp = PendingIntent.GetActivity(
            this,
            0,
            new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        return builder
            .SetContentTitle("مراقبة المشاريع")
            .SetContentText("الفحص الدوري يعمل في الخلفية")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetOngoing(true)
            .SetContentIntent(openApp)
            .Build();
    }
}
