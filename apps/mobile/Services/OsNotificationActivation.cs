using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK.Services;

/// <summary>
/// Shared contract and tap-activation handler for OS-delivered notifications on mobile.
/// <para>
/// Both platform senders stamp the same activation payload the Windows toast carries
/// (<c>projectId=…&amp;sourceId=…</c> for a single project, <c>filter=unread&amp;sourceId=…</c>
/// for a grouped batch — see <c>WinRtVariation.BuildIndividualToastXml</c>): Android delivers it
/// as an intent extra on the launch <c>Intent</c> and iOS as
/// <c>UNNotificationContent.UserInfo[ArgsKey]</c>. Tapping the notification lands in
/// <see cref="HandleAsync"/>, which performs the same morph-first navigation
/// <c>ToastActivator.OnActivated</c> does on Windows: resolve the target route first, permanently
/// morph to the payload's source via <see cref="SourceMorph.Apply"/>, then
/// <see cref="AppRoutes.NavigateAsync"/>.
/// </para>
/// </summary>
public static class OsNotificationActivation
{
    /// <summary>Key under which the activation argument string travels: Android intent extra
    /// (<c>Intent.GetStringExtra</c>) and iOS <c>UNNotificationContent.UserInfo</c> entry.</summary>
    public const string ArgsKey = "mostaqlk.args";

    /// <summary>
    /// Builds the desktop-compatible activation argument string for a notification batch.
    /// A single-project batch deep-links to that project's details; a multi-project batch
    /// (always single-source — <c>NotificationGrouper</c> buckets per source) links to the
    /// feed's unread filter. Every payload carries <c>sourceId</c> so activation morphs to the
    /// producing source instead of whichever source happens to be active.
    /// </summary>
    public static PlainString BuildActivationArgs(IReadOnlyList<ProjectSummary> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);

        if (projects.Count == 0)
        {
            return PlainString.Empty;
        }

        if (projects.Count == 1)
        {
            var project = projects[0];
            return PlainString.From($"projectId={project.ProjectId.Primitive.Value}&sourceId={Uri.EscapeDataString(project.Source.ToString())}");
        }

        return PlainString.From($"filter=unread&sourceId={Uri.EscapeDataString(projects[0].Source.ToString())}");
    }

    /// <summary>
    /// Handles an OS notification tap: parses the activation args, morphs to the payload's
    /// source, and navigates. Safe to call from any thread and at any app-lifecycle point —
    /// marshals to the UI thread, waits (bounded) for <see cref="Shell.Current"/> on cold
    /// starts, and never throws into the platform callback that invoked it.
    /// </summary>
    public static void HandleAsync(PlainString? rawArgs)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => HandleAsync(rawArgs));
            return;
        }

        _ = HandleOnMainThreadAsync(rawArgs?.Value);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OsNotificationActivation.HandleOnMainThreadAsync")]
    private static async Task HandleOnMainThreadAsync(string? rawArgs)
    {
        var checkpoint = PlainString.From("OsNotificationActivation.HandleAsync");
        try
        {
            InteractionLogger.Mark(checkpoint, PlainString.From("A"), new { Arguments = rawArgs });

            var args = ParseArguments(rawArgs);
            if (args.Count == 0)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "empty-args" });
                return;
            }

            if (args.TryGetValue("openUrl", out var url) && !string.IsNullOrWhiteSpace(url))
            {
                NotificationUrlLauncher.OpenUrl(PlainString.From(url), NonEmptyString.From(PlainString.From("OsNotificationActivation.HandleAsync")));
                return;
            }

            // Decide the target route FIRST, before waiting on cold-start readiness, so a malformed
            // project payload is ignored outright — same rule as ToastActivator: a project click
            // whose sourceId is missing or unparsable is a stale/corrupt payload and must not fall
            // back to the default source's same-numbered project.
            var target = AppRoutes.Projects;
            SourceProjectId? tappedProject = null;
            if (args.TryGetValue(AppRoutes.ProjectIdQueryParam, out var projectIdStr)
                && long.TryParse(projectIdStr, CultureInfo.InvariantCulture, out var rawProjectId)
                && SiteProjectId.TryFrom(PlainLong.From(rawProjectId), out var projectId))
            {
                if (!args.TryGetValue(AppRoutes.SourceIdQueryParam, out var sourceStr)
                    || !SourceId.TryFrom(PlainString.From(sourceStr), out var projectSource))
                {
                    InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "ignored-missing-source-id", ProjectId = rawProjectId });
                    return;
                }

                tappedProject = new SourceProjectId(projectSource, projectId);
                target = AppRoutes.ProjectDetails(projectSource, projectId);
            }
            else if (args.TryGetValue("filter", out var filter)
                && string.Equals(filter, "unread", StringComparison.OrdinalIgnoreCase))
            {
                // Grouped-batch payload: land on the projects tab with the unread filter on.
                target = AppRoutePath.From(PlainString.From("//MainWindowPage?filter=unread"));
            }

            // Cold start: the OS can deliver the tap before DI services, onboarding completion,
            // or Shell exist (process was dead). Wait bounded for all three rather than dropping
            // the navigation prematurely or racing AppShell.OnLoaded.
            OnboardingStateService? onboarding = null;
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var currentServices = IPlatformApplication.Current?.Services;
                if (currentServices is not null && Shell.Current is not null)
                {
                    onboarding = currentServices.GetService<OnboardingStateService>();
                    if (onboarding?.IsCompleted.Value == true)
                    {
                        break;
                    }
                }

                await Task.Delay(250);
            }

            var services = IPlatformApplication.Current?.Services;
            if (services is null)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "no-services" });
                return;
            }

            if (Shell.Current is null)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "shell-never-ready" });
                return;
            }

            if (onboarding?.IsCompleted.Value != true)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "onboarding-incomplete" });
                return;
            }

            // Morph-first (contract §6): permanently morph to the tapped notification's source
            // before navigating — no-op when already active.
            if (args.TryGetValue(AppRoutes.SourceIdQueryParam, out var morphStr)
                && SourceId.TryFrom(PlainString.From(morphStr), out var morphSource))
            {
                SourceMorph.Apply(
                    services.GetService<ISettingsRepository>(),
                    services.GetService<GlobalAppStatusService>(),
                    services.GetService<IBrandTokenProvider>(),
                    morphSource);
            }

            // A tapped single-project notification means "I saw this one": mark it read through
            // the same optimistic+persisted path the details page uses.
            if (tappedProject is { } tapped)
            {
                try
                {
                    services.GetService<SourceFeedStore>()?.ApplyOptimisticRead(tapped.Source, tapped.ProjectId);
                    _ = services.GetService<IProjectRepository>()?.MarkAsReadAsync(tapped);
                }
                catch (Exception ex)
                {
                    InteractionLogger.Fault(checkpoint, ex, new { Reason = "mark-read-failed" });
                }
            }

            await AppRoutes.NavigateAsync(target);
            InteractionLogger.Mark(checkpoint, PlainString.From("C"), new { Target = target.Primitive.Value });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(checkpoint, ex, new { Arguments = rawArgs });
            CrashReporter.Report(
                NonEmptyString.From(PlainString.From("OsNotificationActivation.HandleAsync")),
                ex,
                new { Arguments = rawArgs },
                isFatal: PlainBool.False);
        }
    }

    private static Dictionary<string, string> ParseArguments(string? rawArgs)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rawArgs))
        {
            return result;
        }

        foreach (var pair in rawArgs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            // Values are Uri.EscapeDataString-encoded by the sender so their own '&'/'='
            // characters survive this naive '&'-separated split intact.
            result[pair[..idx]] = Uri.UnescapeDataString(pair[(idx + 1)..]);
        }

        return result;
    }
}
