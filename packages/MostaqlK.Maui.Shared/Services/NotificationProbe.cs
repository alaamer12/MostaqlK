using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// A dev-only launch flag that pushes one synthetic project through the app's real notification path.
/// <para>
/// Why this exists when <c>tools/ToastLab</c> already fires toasts: ToastLab links the same branding
/// code but supplies its own cache directory and content root as arguments. The one thing it therefore
/// cannot test is the app resolving those paths for itself — a wrong path inside the host looks exactly
/// like "branding works in the harness, nothing on screen". This flag exercises
/// <see cref="INotificationDispatcher"/>, <see cref="NotificationGrouper"/> and
/// <see cref="MostaqlK.Infrastructure.Notifications.ToastBrandingResolver"/> as the running app uses
/// them, deterministically, without waiting for a real project to be discovered on a live site.
/// </para>
/// <para>
/// It is inert outside a Debug build — <see cref="IsRequested"/> is the single gate, so there is no
/// second place for the condition to be forgotten. The synthetic project touches no database: the
/// dispatcher only buffers, counts the badge and appends in-memory history.
/// </para>
/// </summary>
public static class NotificationProbe
{
    public const string Argument = "--test-toast";

    public static PlainBool IsRequested(IReadOnlyList<PlainString> args) =>
#if DEBUG
        PlainBool.From(args.Any(a => string.Equals(a.Value, Argument, StringComparison.OrdinalIgnoreCase)));
#else
        PlainBool.False;
#endif

    /// <summary>
    /// Which source to pretend produced it: <c>--test-toast nafezly</c>, or the source the app is
    /// currently projecting when no name follows the flag.
    /// </summary>
    public static SourceId RequestedSource(IReadOnlyList<PlainString> args, SourceId activeSource)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i].Value, Argument, StringComparison.OrdinalIgnoreCase)
                && SourceId.TryFrom(PlainString.From(args[i + 1].Value), out var named))
            {
                return named;
            }
        }

        return activeSource;
    }

    /// <summary>
    /// Sends one synthetic project. Returns false (and logs why) rather than throwing: a probe that
    /// faults must not take the app down with it.
    /// </summary>
    public static async Task<PlainBool> RunAsync(
        INotificationDispatcher? dispatcher,
        NotificationGrouper? grouper,
        ISourceDescriptor? descriptor,
        SourceId source,
        CancellationToken cancellationToken = default)
    {
        if (dispatcher is null)
        {
            InteractionLogger.Mark(PlainString.From("NotificationProbe.Run"), PlainString.From("B"), "no-dispatcher");
            return PlainBool.False;
        }

        var site = descriptor?.Domain.ToString() ?? source.ToString();
        var project = new ProjectSummary
        {
            Source = source,
            ProjectId = SiteProjectId.From(PlainLong.From(1)),
            Title = ProjectTitle.From(PlainString.From("إشعار تجريبي — تحقق من الشعار والنطاق العلوي")),
            Url = ProjectUrl.From(PlainString.From($"https://{site}/project/1")),
            ClientName = PlainString.From("ToastLab"),
            Description = PlainString.From("مشروع اصطناعي يمر بمسار الإشعارات الحقيقي داخل التطبيق للتأكد من دقة المسارات."),
        };

        try
        {
            // The two branches stay apart because Result throws when Error is read on an ok value.
            var result = await dispatcher.NotifyNewProjectsAsync((global::MostaqlK.Models.ProjectSummary[])[project], cancellationToken).ConfigureAwait(false);
            if (result.IsOk.Value)
            {
                // Grouping is on by default and its mode may wait for the minute boundary, which would
                // make a dev probe a minute-long wait. FlushNow is the same path the app shutdown uses,
                // so nothing is bypassed — only the clock is.
                grouper?.FlushNow();
                InteractionLogger.Mark(PlainString.From("NotificationProbe.Run"), PlainString.From("A"), new { Source = source.ToString() });
                return PlainBool.True;
            }

            InteractionLogger.Mark(PlainString.From("NotificationProbe.Run"), PlainString.From("B"), new { Source = source.ToString(), Error = result.Error.ToString() });
            return PlainBool.False;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NotificationProbe.Run"), ex, new { Source = source.ToString() });
            return PlainBool.False;
        }
    }
}
