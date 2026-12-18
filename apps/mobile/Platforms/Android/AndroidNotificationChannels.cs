using MostaqlK.Core.Platform;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Single-origin registry for Android notification channel IDs, display names, and service actions.
/// Shared by <see cref="AndroidNotificationSender"/> and <see cref="MostaqlK.Background.PollForegroundService"/>
/// so channel separation (silent monitoring vs. alerting project feed) never drifts.
/// </summary>
internal static class AndroidNotificationChannels
{
    /// <summary>Channel ID for silent ongoing background monitoring (<c>NotificationImportance.Low</c>).</summary>
    public static string MonitoringChannelId => $"{ChannelIdentity.AppName}.poll".ToLowerInvariant();

    /// <summary>User-visible channel name for ongoing background monitoring.</summary>
    public static string MonitoringChannelName => $"{ChannelIdentity.AppName} — مراقبة المشاريع";

    /// <summary>Channel ID for alerting new-project notifications (<c>NotificationImportance.Default</c>).</summary>
    public static string ProjectsChannelId => $"{ChannelIdentity.AppName}.projects".ToLowerInvariant();

    /// <summary>User-visible channel name for new-project notifications.</summary>
    public static string ProjectsChannelName => $"{ChannelIdentity.AppName} — مشاريع جديدة";

    /// <summary>Intent action fired when the user taps "إيقاف" on the ongoing monitoring notification.</summary>
    public static string StopPollAction => $"{ChannelIdentity.AppName}.action.STOP_POLL";
}
