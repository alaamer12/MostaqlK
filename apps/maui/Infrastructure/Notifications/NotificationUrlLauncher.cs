using System.Diagnostics;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Shared "open URL in default browser" helper used by both toast variations' source-link button
/// button handlers (<c>ToastActivator</c> for <c>WinRtVariation</c>,
/// <c>WinAppSdkVariation.OnNotificationInvoked</c> for the modern SDK path).
/// <para>
/// Both variations previously delegated the actual browser launch to the OS itself
/// (<c>activationType='protocol'</c> / <c>SetInvokeUri</c>): if that silently failed, nothing in
/// <see cref="InteractionLogger"/> would ever record it, making "the button does not work" reports
/// impossible to trace. Routing the click through our own COM/event activation and launching the
/// URL here via <c>Process.Start</c> makes every attempt (and any failure) fully logged.
/// </para>
/// </summary>
public static class NotificationUrlLauncher
{
    /// <summary>
    /// Validates raw <paramref name="url"/> into a <see cref="ProjectUrl"/> and opens it in the
    /// system's default browser, logging the attempt and outcome under <paramref name="checkpoint"/>.
    /// </summary>
    public static void OpenUrl(PlainString url, NonEmptyString checkpoint)
    {
        if (!ProjectUrl.TryFrom(url, out var projectUrl))
        {
            InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("A"), new { Url = url.Value });
            InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("B"), new { Reason = "invalid-url", Url = url.Value });
            return;
        }

        OpenUrl(projectUrl, checkpoint);
    }

    /// <summary>
    /// Opens a validated <paramref name="url"/> in the system's default browser, logging the attempt
    /// and its outcome under <paramref name="checkpoint"/>.
    /// </summary>
    public static void OpenUrl(ProjectUrl url, NonEmptyString checkpoint)
    {
        var rawUrl = url.ToString();
        InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("A"), new { Url = rawUrl });

        try
        {
#if WINDOWS || MACCATALYST
            Process.Start(new ProcessStartInfo(new Uri(rawUrl, UriKind.Absolute).AbsoluteUri) { UseShellExecute = true });
            InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("C"), new { Reason = "process-started", Url = rawUrl });
#else
            _ = Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(rawUrl, UriKind.Absolute));
            InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("C"), new { Reason = "launcher-opened", Url = rawUrl });
#endif
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From($"{checkpoint.Value}.OpenUrl"), ex, new { Url = rawUrl });
        }
    }
}
