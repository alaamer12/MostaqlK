using BackgroundTasks;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Background;

/// <summary>
/// iOS background refresh for the feed poll (mobile-requirements "Background Execution /
/// Persistent Polling"). iOS gives no persistent-background equivalent of the desktop tray or
/// the Android foreground service: <see cref="BGAppRefreshTask"/> is the only honest mechanism,
/// and the system alone decides when it fires (typically a few times a day, never on a timer the
/// app controls). Registered from <see cref="AppDelegate.FinishedLaunching"/> after
/// <see cref="ChannelIdentity"/> is initialized, rescheduled on launch/background/wake, and runs
/// ONE <see cref="IPollService.PollOnceAsync"/> cycle per pollable source per wake.
/// </summary>
public static class BgAppRefresh
{
    /// <summary>Channel-scoped task identifier — matches the two whitelisted entries in Info.plist.</summary>
    public static NonEmptyString TaskIdentifier =>
        NonEmptyString.From(PlainString.From(ChannelIdentity.AppName + ".BgRefresh"));

    /// <summary>Earliest the system may fire the next request; iOS spaces actual runs far wider.</summary>
    private static readonly TimeSpan RescheduleDelay = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Registers the <see cref="BGAppRefreshTask"/> handler with <see cref="BGTaskScheduler"/> and
    /// submits the initial refresh request. Call from <see cref="AppDelegate.FinishedLaunching"/>.
    /// </summary>
    public static void Register()
    {
        try
        {
            BGTaskScheduler.Shared.Register(TaskIdentifier.Value, null, HandleTask);
            Schedule();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("BgAppRefresh.Register"), ex);
        }
    }

    /// <summary>
    /// Submits the next <see cref="BGAppRefreshTaskRequest"/> to iOS. Best-effort: failures are
    /// logged via <see cref="InteractionLogger.Fault"/> and never break app lifecycle callbacks.
    /// </summary>
    public static void Schedule()
    {
        try
        {
            using var request = new BGAppRefreshTaskRequest(TaskIdentifier.Value)
            {
                EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(RescheduleDelay.TotalSeconds),
            };
            BGTaskScheduler.Shared.Submit(request, out var error);
            if (error is not null)
            {
                InteractionLogger.Mark(
                    PlainString.From("BgAppRefresh.Schedule"),
                    PlainString.From("B"),
                    new { Reason = "submit-error", Error = error.LocalizedDescription });
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("BgAppRefresh.Schedule"), ex);
        }
    }

    private static void HandleTask(BGTask task)
    {
        // Apple requires the next request be submitted before the task completes — reschedule
        // first so a crash mid-poll can never silently end the refresh chain.
        Schedule();

        var cts = new CancellationTokenSource();
        var completedFlag = 0;

        void Complete(bool success)
        {
            if (Interlocked.Exchange(ref completedFlag, 1) == 0)
            {
                task.SetTaskCompleted(success);
            }
        }

        if (task is BGAppRefreshTask refresh)
        {
            refresh.ExpirationHandler = () =>
            {
                cts.Cancel();
                Complete(false);
            };
        }

        _ = RunPollOnceAsync(cts, Complete);
    }

    private static async Task RunPollOnceAsync(CancellationTokenSource cts, Action<bool> complete)
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var flags = services?.GetService<IFeatureFlagEvaluator>();
            var settings = services?.GetService<ISettingsRepository>();
            if ((flags is not null && !flags.IsEnabled(FeatureFlags.MobileBackgroundPolling).Value)
                || (settings?.GetGlobal(SettingsKeys.MobileBackgroundUserStopped, false) ?? false))
            {
                complete(true);
                return;
            }

            var onboarding = services?.GetService<OnboardingStateService>();
            if (onboarding is null || !onboarding.IsCompleted.Value)
            {
                complete(true);
                return;
            }

            var lifecycle = services?.GetService<AppLifecycleService>();
            if (lifecycle is not null)
            {
                if (Microsoft.Maui.Controls.Application.Current?.Windows.Count is null or 0)
                {
                    lifecycle.IsInBackground = PlainBool.True;
                }

                lifecycle.IsReadyToNotify = PlainBool.True;
            }

            var orchestrator = services?.GetService<SourcePipelineOrchestrator>();
            if (orchestrator is not null)
            {
                // Same gates the loop applies: user-paused and platform-disabled both mean "do not
                // contact the site". Status==Polling guards overlap with the in-process loop's tick.
                foreach (var poll in orchestrator.All
                    .Select(static pipeline => pipeline.Poll)
                    .Where(static poll => poll is { IsPaused.Value: false, PlatformEnabled.Value: true }
                        && poll.Status != PollServiceStatus.Polling))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    _ = await poll.PollOnceAsync(cts.Token).ConfigureAwait(false);
                }
            }

            complete(true);
        }
        catch (OperationCanceledException)
        {
            complete(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("BgAppRefresh.RunPollOnce"), ex);
            complete(false);
        }
        finally
        {
            cts.Dispose();
        }
    }
}
