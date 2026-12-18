using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using MostaqlK.Core;
using MostaqlK.Core.Notifications;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Android half of <see cref="INotificationSender"/>: posts a regular system notification through
/// <see cref="NotificationManager"/> on a dedicated channel. Tapping it relaunches
/// <see cref="MainActivity"/> with the <see cref="OsNotificationActivation.ArgsKey"/> extra;
/// <see cref="MainActivity"/> forwards it to <see cref="OsNotificationActivation.HandleAsync"/>,
/// which performs the same morph-first deep-link navigation the Windows toast activations do.
/// <para>
/// Delivery is gated exactly like the Windows sender: nothing is posted while the app is in the
/// foreground or before startup readiness — the in-app badge and flyout history already cover
/// that window, and a heads-up notification over the UI the user is looking at is noise.
/// </para>
/// </summary>
public sealed class AndroidNotificationSender : INotificationSender
{
    private static string ChannelId => AndroidNotificationChannels.ProjectsChannelId;
    private static string ChannelName => AndroidNotificationChannels.ProjectsChannelName;

    private static int _nextId = 1000;
    private static int _channelEnsured;

    private readonly AppLifecycleService _appLifecycleService;

    public AndroidNotificationSender(AppLifecycleService appLifecycleService)
    {
        _appLifecycleService = appLifecycleService;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Result<PlainBool>>(cancellationToken);
        }

        if (projects.Count == 0)
        {
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        var context = Platform.AppContext;
        var manager = context?.GetSystemService(Context.NotificationService) as NotificationManager;
        if (context is null || manager is null)
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("B"), new { Reason = "no-notification-service", Count = projects.Count });
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        if (!HasNotificationPermission(context))
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("B"), new { Reason = "permission-not-granted", Count = projects.Count });
            return Task.FromResult(Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(
                new InvalidOperationException("POST_NOTIFICATIONS was not granted."), PlainString.From("Android notification"))));
        }

        var isInBackground = _appLifecycleService.IsInBackground;
        var isReady = _appLifecycleService.IsReadyToNotify;
        if (!isReady.Value || !isInBackground.Value)
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("C"), new
            {
                Reason = "skip-not-in-background-or-not-ready",
                IsReady = isReady,
                IsInBackground = isInBackground,
                Count = projects.Count
            });
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureChannel(manager);

            var args = OsNotificationActivation.BuildActivationArgs(projects).Value;
            var sourceGroupKey = $"{ChannelId}.{projects[0].Source}";

            var (title, text) = projects.Count == 1
                ? FormatIndividual(projects[0])
                : (NotificationCopy.GroupedHeader(projects[0].Source, PositiveInt.From(PlainInt.From(projects.Count))).Value, string.Empty);

            var notificationId = GetNextId();
            var notification = BuildNotification(context, title, text, args, sourceGroupKey, notificationId);
            manager.Notify(notificationId, notification);

            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("A"), new { Count = projects.Count, NotificationId = notificationId });
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }
        catch (Exception ex) when (ex is not global::System.OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidNotificationSender.SendAsync"), ex, new { Count = projects.Count });
            return Task.FromResult(Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(ex, PlainString.From("Android notification"))));
        }
    }

    private static (string Title, string Text) FormatIndividual(ProjectSummary project)
    {
        var payload = NotificationPayloadFormatter.FormatIndividual(
            PlainString.From(project.Title.ToString()),
            project.Description);
        return (payload.Title.Value, payload.Body.Value);
    }

    private static void EnsureChannel(NotificationManager manager)
    {
        if (Volatile.Read(ref _channelEnsured) == 1)
        {
            return;
        }

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var channel = new NotificationChannel(ChannelId, ChannelName, NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
        }

        Interlocked.Exchange(ref _channelEnsured, 1);
    }

    private static Notification BuildNotification(Context context, string title, string text, string activationArgs, string sourceGroupKey, int notificationId)
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(context, ChannelId)
            : new Notification.Builder(context);

        var launch = new Intent(context, typeof(MainActivity));
        launch.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        launch.PutExtra(OsNotificationActivation.ArgsKey, activationArgs);

        var pendingFlags = PendingIntentFlags.UpdateCurrent;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            pendingFlags |= PendingIntentFlags.Immutable;
        }

        var pendingIntent = PendingIntent.GetActivity(context, notificationId, launch, pendingFlags);

        builder
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetStyle(new Notification.BigTextStyle().BigText(text))
            .SetAutoCancel(true)
            .SetContentIntent(pendingIntent);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.N)
        {
            builder.SetGroup(sourceGroupKey);
        }

        return builder.Build();
    }

    private static bool HasNotificationPermission(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu)
        {
            return true;
        }

        return context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) == Permission.Granted;
    }

    private static int GetNextId() => Interlocked.Increment(ref _nextId);
}
