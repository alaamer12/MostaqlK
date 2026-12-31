using Android.App;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Single-origin registry for Android notification channel groups, partitioned immutable channels
/// (<c>projects_critical</c>, <c>projects_updates</c>, <c>monitoring_status</c>), localized display
/// labels resolved through <see cref="BuiltInLanguagePacks"/>, and service actions.
/// Shared by <see cref="AndroidNotificationSender"/> and <see cref="MostaqlK.Background.PollForegroundService"/>.
/// </summary>
internal static class AndroidNotificationChannels
{
    private const string MonitoringNameKey = "notification.channel.monitoring";
    private const string ProjectsNameKey = "notification.channel.projects";
    private const string ProjectsCriticalNameKey = "notification.channel.projects_critical";
    private const string MonitoringRunningKey = "notification.monitoring.running";
    private const string MonitoringStopKey = "notification.monitoring.stop";

    /// <summary>Channel group ID isolating Stable and Canary notification channels.</summary>
    public static string ChannelGroupId => $"{ChannelIdentity.AppName}.notifications".ToLowerInvariant();

    /// <summary>User-visible channel group name matching the channel-scoped app name.</summary>
    public static string ChannelGroupName => ChannelIdentity.AppName;

    /// <summary>Channel ID for silent ongoing background monitoring (<c>NotificationImportance.Low</c>).</summary>
    public static string MonitoringChannelId => $"{ChannelIdentity.AppName}.monitoring_status".ToLowerInvariant();

    /// <summary>Localized user-visible channel name for ongoing background monitoring.</summary>
    public static string MonitoringChannelName => $"{ChannelIdentity.AppName} - {LocalizedLabel(MonitoringNameKey)}";

    /// <summary>Channel ID for standard new-project alerts (<c>NotificationImportance.Default</c>).</summary>
    public static string ProjectsChannelId => $"{ChannelIdentity.AppName}.projects_updates".ToLowerInvariant();

    /// <summary>Localized user-visible channel name for standard new-project alerts.</summary>
    public static string ProjectsChannelName => $"{ChannelIdentity.AppName} - {LocalizedLabel(ProjectsNameKey)}";

    /// <summary>Channel ID for high-priority saved-query matches (<c>NotificationImportance.High</c>).</summary>
    public static string ProjectsCriticalChannelId => $"{ChannelIdentity.AppName}.projects_critical".ToLowerInvariant();

    /// <summary>Localized user-visible channel name for high-priority saved-query matches.</summary>
    public static string ProjectsCriticalChannelName => $"{ChannelIdentity.AppName} - {LocalizedLabel(ProjectsCriticalNameKey)}";

    /// <summary>Localized body text for the ongoing background monitoring notification.</summary>
    public static string MonitoringRunningText => LocalizedLabel(MonitoringRunningKey);

    /// <summary>Localized stop-action button label on the ongoing background monitoring notification.</summary>
    public static string MonitoringStopActionLabel => LocalizedLabel(MonitoringStopKey);

    /// <summary>Intent action fired when the user taps Stop on the ongoing monitoring notification.</summary>
    public static string StopPollAction => $"{ChannelIdentity.AppName}.action.STOP_POLL";

    /// <summary>
    /// Ensures the channel group and all three immutable partitioned channels exist on API 26+.
    /// Safe to invoke idempotently from both <see cref="AndroidNotificationSender"/> and
    /// <see cref="MostaqlK.Background.PollForegroundService"/>.
    /// </summary>
    public static void EnsureChannels(NotificationManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        var group = new NotificationChannelGroup(ChannelGroupId, ChannelGroupName);
        manager.CreateNotificationChannelGroup(group);

        var monitoring = new NotificationChannel(MonitoringChannelId, MonitoringChannelName, NotificationImportance.Low)
        {
            Group = ChannelGroupId,
        };
        var updates = new NotificationChannel(ProjectsChannelId, ProjectsChannelName, NotificationImportance.Default)
        {
            Group = ChannelGroupId,
        };
        var critical = new NotificationChannel(ProjectsCriticalChannelId, ProjectsCriticalChannelName, NotificationImportance.High)
        {
            Group = ChannelGroupId,
        };

        manager.CreateNotificationChannels([monitoring, updates, critical]);
    }

    private static string LocalizedLabel(string key)
    {
        var labelKey = LabelKey.From(PlainString.From(key));
        if (BuiltInLanguagePacks.ArabicLanguagePack.Labels.TryGetValue(labelKey, out var ar))
        {
            return ar.Value;
        }

        if (BuiltInLanguagePacks.EnglishLanguagePack.Labels.TryGetValue(labelKey, out var en))
        {
            return en.Value;
        }

        return key;
    }
}
