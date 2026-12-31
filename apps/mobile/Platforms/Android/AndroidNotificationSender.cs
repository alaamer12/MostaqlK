using System.Text;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using MostaqlK.Core;
using MostaqlK.Core.Notifications;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Android half of <see cref="INotificationSender"/>: posts system notifications through
/// <see cref="NotificationManager"/> using the partitioned immutable channels declared in
/// <see cref="AndroidNotificationChannels"/>. Hardened per <c>ADR-0024</c> §4.3:
/// <list type="bullet">
/// <item>3-layer diagnostic preflight (<c>POST_NOTIFICATIONS</c>, <c>AreNotificationsEnabled</c>, channel importance, group block status).</item>
/// <item>Deterministic persistent <c>notificationId</c>/<c>requestCode</c> derived from <c>(sourceId, projectExternalId)</c> FNV-1a hash.</item>
/// <item>Companion <c>SetGroupSummary(true)</c> notification per <c>sourceGroupKey</c>.</item>
/// <item>Direct <see cref="TaskStackBuilder"/> synthetic parent back-stack targeting <see cref="MainActivity"/> (zero trampolines).</item>
/// <item>Rolling 500-ID push-event deduplication hook via <see cref="MobileOfflineOutboxStore"/>.</item>
/// </list>
/// </summary>
public sealed class AndroidNotificationSender : INotificationSender
{
    private static string DefaultChannelId => AndroidNotificationChannels.ProjectsChannelId;
    private static string CriticalChannelId => AndroidNotificationChannels.ProjectsCriticalChannelId;
    private static int _channelEnsured;

    private readonly AppLifecycleService _appLifecycleService;
    private readonly MobileOfflineOutboxStore? _outboxStore;

    /// <summary>Creates a new <see cref="AndroidNotificationSender"/>.</summary>
    public AndroidNotificationSender(
        AppLifecycleService appLifecycleService,
        MobileOfflineOutboxStore? outboxStore = null)
    {
        _appLifecycleService = appLifecycleService;
        _outboxStore = outboxStore;
    }

    /// <summary>
    /// Checks and records <paramref name="eventId"/> in the rolling 500-row deduplication ledger.
    /// Returns <see langword="false"/> when the event was already delivered so callers suppress duplicate alerts.
    /// </summary>
    public async Task<bool> TryAcceptPushEventAsync(PushEventId eventId, CancellationToken cancellationToken = default)
    {
        if (_outboxStore is null)
        {
            return true;
        }

        var accepted = await _outboxStore.TryRecordPushEventAsync(eventId, cancellationToken).ConfigureAwait(false);
        return accepted.Value;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
        => SendCoreAsync(projects, isCritical: false, pushEventId: null, cancellationToken);

    /// <summary>
    /// Sends a project alert on either <c>projects_updates</c> or <c>projects_critical</c>,
    /// optionally deduplicated against <paramref name="pushEventId"/>.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SendCoreAsync(
        IReadOnlyList<ProjectSummary> projects,
        bool isCritical,
        PushEventId? pushEventId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (cancellationToken.IsCancellationRequested)
        {
            return await Task.FromCanceled<Result<PlainBool>>(cancellationToken).ConfigureAwait(false);
        }

        if (projects.Count == 0)
        {
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        if (pushEventId is { } eventId && !await TryAcceptPushEventAsync(eventId, cancellationToken).ConfigureAwait(false))
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("C"), new
            {
                Reason = "duplicate-push-event-suppressed",
                EventId = eventId.ToString(),
            });
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        var context = Platform.AppContext;
        var manager = context?.GetSystemService(Context.NotificationService) as NotificationManager;
        if (context is null || manager is null)
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("B"), new { Reason = "no-notification-service", Count = projects.Count });
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        EnsureChannel(manager);
        var targetChannelId = isCritical ? CriticalChannelId : DefaultChannelId;

        var preflightFailure = CheckDeliveryPreflight(context, manager, targetChannelId);
        if (preflightFailure is not null)
        {
            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("B"), new
            {
                Reason = preflightFailure,
                ChannelId = targetChannelId,
                Count = projects.Count,
            });
            return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(
                new InvalidOperationException($"Android notification blocked at preflight: {preflightFailure}."),
                PlainString.From("Android notification")));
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
                Count = projects.Count,
            });
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var source = projects[0].Source;
            var args = OsNotificationActivation.BuildActivationArgs(projects).Value;
            var sourceGroupKey = $"{targetChannelId}.{source}";

            var (title, text) = projects.Count == 1
                ? FormatIndividual(projects[0])
                : (NotificationCopy.GroupedHeader(source, PositiveInt.From(PlainInt.From(projects.Count))).Value, string.Empty);

            var entityKey = projects.Count == 1
                ? projects[0].Id.ToString()
                : $"batch:{projects.Count}:{args}";
            var notificationId = ComputeDeterministicId($"{source}:{entityKey}");
            var summaryId = ComputeDeterministicId($"summary:{sourceGroupKey}");

            var notification = BuildNotification(context, targetChannelId, title, text, args, sourceGroupKey, notificationId, isSummary: false);
            manager.Notify(notificationId, notification);

            if (OperatingSystem.IsAndroidVersionAtLeast(24))
            {
                var summaryTitle = NotificationCopy.GroupedHeader(source, PositiveInt.From(PlainInt.From(Math.Max(1, projects.Count)))).Value;
                var summary = BuildNotification(context, targetChannelId, summaryTitle, string.Empty, args, sourceGroupKey, summaryId, isSummary: true);
                manager.Notify(summaryId, summary);
            }

            InteractionLogger.Mark(PlainString.From("AndroidNotificationSender.SendAsync"), PlainString.From("A"), new
            {
                Count = projects.Count,
                NotificationId = notificationId,
                SummaryId = summaryId,
                ChannelId = targetChannelId,
            });
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidNotificationSender.SendAsync"), ex, new { Count = projects.Count });
            return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(ex, PlainString.From("Android notification")));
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

        AndroidNotificationChannels.EnsureChannels(manager);
        Interlocked.Exchange(ref _channelEnsured, 1);
    }

    private static Notification BuildNotification(
        Context context,
        string channelId,
        string title,
        string text,
        string activationArgs,
        string sourceGroupKey,
        int notificationId,
        bool isSummary)
    {
        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            builder = new Notification.Builder(context, channelId);
        }
        else
        {
#pragma warning disable CA1422 // Legacy parameterless Builder is the only channel-less ctor on API 21-25.
            builder = new Notification.Builder(context);
#pragma warning restore CA1422
        }

        var launch = new Intent(context, typeof(MainActivity));
        launch.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        launch.PutExtra(OsNotificationActivation.ArgsKey, activationArgs);

        var pendingFlags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            pendingFlags |= PendingIntentFlags.Immutable;
        }

        // Direct Activity PendingIntent via TaskStackBuilder (zero trampolines, synthetic parent back-stack).
        var stackBuilder = TaskStackBuilder.Create(context);
        stackBuilder?.AddNextIntentWithParentStack(launch);
        var pendingIntent = stackBuilder?.GetPendingIntent(notificationId, pendingFlags)
            ?? PendingIntent.GetActivity(context, notificationId, launch, pendingFlags);

        // Resolve by name: the generated Resource designer collides with Maui.Shared's Resource
        // type (CS0436), and GetIdentifier is immune to designer naming conventions.
        var smallIconId = context.Resources?.GetIdentifier("ic_stat_mostaqlk", "drawable", context.PackageName) ?? 0;
        if (smallIconId == 0)
        {
            smallIconId = global::Android.Resource.Drawable.IcDialogInfo;
        }

        builder
            .SetSmallIcon(smallIconId)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetAutoCancel(true)
            .SetContentIntent(pendingIntent);

        if (!isSummary && !string.IsNullOrEmpty(text))
        {
            builder.SetStyle(new Notification.BigTextStyle().BigText(text));
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(24))
        {
            builder.SetGroup(sourceGroupKey);
            if (isSummary)
            {
                builder.SetGroupSummary(true);
            }
        }

        return builder.Build();
    }

    /// <summary>
    /// 3-layer diagnostic preflight: (1) runtime <c>POST_NOTIFICATIONS</c> grant (API 33+),
    /// (2) app-level <c>AreNotificationsEnabled</c> (API 24+), (3) channel importance &amp; group block status (API 26+/28+).
    /// </summary>
    private static string? CheckDeliveryPreflight(Context context, NotificationManager manager, string channelId)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            return "post-notifications-not-granted";
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(24) && !manager.AreNotificationsEnabled())
        {
            return "app-notifications-disabled";
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var channel = manager.GetNotificationChannel(channelId);
            if (channel is not null && channel.Importance == NotificationImportance.None)
            {
                return "channel-importance-none";
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(28) && channel?.Group is { Length: > 0 } groupId)
            {
                var group = manager.GetNotificationChannelGroup(groupId);
                if (group is { IsBlocked: true })
                {
                    return "channel-group-blocked";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Computes a stable, positive, non-zero 32-bit FNV-1a notification ID / <c>PendingIntent</c>
    /// requestCode so restarts never overwrite unrelated active tray items.
    /// </summary>
    internal static int ComputeDeterministicId(string stableKey)
    {
        const uint offsetBasis = 2166136261u;
        const uint prime = 16777619u;

        uint hash = offsetBasis;
        foreach (var b in Encoding.UTF8.GetBytes(stableKey))
        {
            hash ^= b;
            hash *= prime;
        }

        var positive = (int)(hash & 0x7FFFFFFFu);
        return positive == 0 ? 1 : positive;
    }
}
