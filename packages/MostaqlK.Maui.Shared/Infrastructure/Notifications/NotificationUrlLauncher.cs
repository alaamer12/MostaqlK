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
public static partial class NotificationUrlLauncher
{
#pragma warning disable S3251 // Deliberate no-op on mobile platforms; Windows/MacCatalyst partials launch via shell process.
    static partial void TryOpenDirectProcess(string url, ref bool handled);
#pragma warning restore S3251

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
            var uri = new Uri(rawUrl, UriKind.Absolute);
            var handled = false;
#pragma warning disable S3251 // Deliberate no-op on platforms without a direct-process opener.
            TryOpenDirectProcess(uri.AbsoluteUri, ref handled);
#pragma warning restore S3251

            if (handled)
            {
                InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("C"), new { Reason = "process-started", Url = rawUrl });
            }
            else
            {
                _ = Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(uri);
                InteractionLogger.Mark(PlainString.From($"{checkpoint.Value}.OpenUrl"), PlainString.From("C"), new { Reason = "launcher-opened", Url = rawUrl });
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From($"{checkpoint.Value}.OpenUrl"), ex, new { Url = rawUrl });
        }
    }
}
