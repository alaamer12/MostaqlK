using System.Runtime.CompilerServices;
using BackgroundTasks;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core.Platform;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Background;

/// <summary>
/// iOS background refresh for the feed poll (mobile-requirements "Background Execution /
/// Persistent Polling"). iOS gives no persistent-background equivalent of the desktop tray or
/// the Android foreground service: <see cref="BGAppRefreshTask"/> is the only honest mechanism,
/// and the system alone decides when it fires (typically a few times a day, never on a timer the
/// app controls). This unit registers the task before launch completes (module initializer —
/// earlier than FinishedLaunching, which satisfies Apple's registration window without touching
/// AppDelegate, owned by the notifications task), reschedules on every fire, and runs ONE
/// <see cref="IPollService.PollOnceAsync"/> cycle per wake — the managed poll loop is not relied
/// on in the background because iOS suspends it regardless.
/// </summary>
public static class BgAppRefresh
{
    /// <summary>Channel-scoped task identifier — matches the two whitelisted entries in Info.plist.</summary>
    public static string TaskIdentifier => ChannelIdentity.AppName + ".BgRefresh";

    /// <summary>Earliest the system may fire the next request; iOS spaces actual runs far wider.</summary>
    private static readonly TimeSpan RescheduleDelay = TimeSpan.FromMinutes(15);

    [ModuleInitializer]
    internal static void Register()
    {
        BGTaskScheduler.Shared.Register(TaskIdentifier, null, HandleTask);
        Schedule();
    }

    private static void Schedule()
    {
        try
        {
            var request = new BGAppRefreshTaskRequest(TaskIdentifier)
            {
                EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(RescheduleDelay.TotalSeconds),
            };
            BGTaskScheduler.Shared.Submit(request, out _);
        }
        catch
        {
            // Best-effort: a failed submit just means no wake until the next app launch re-arms it.
        }
    }

    private static void HandleTask(BGTask task)
    {
        // Apple requires the next request be submitted before the task completes — reschedule
        // first so a crash mid-poll can never silently end the refresh chain.
        Schedule();

        if (task is BGAppRefreshTask refresh)
        {
            refresh.ExpirationHandler = () => task.SetTaskCompleted(false);
        }

        _ = RunPollOnceAsync(task);
    }

    private static async Task RunPollOnceAsync(BGTask task)
    {
        try
        {
            var poll = IPlatformApplication.Current?.Services?.GetService<IPollService>();
            // Same gates the loop applies: user-paused and platform-disabled both mean "do not
            // contact the site". Status==Polling guards the rare overlap with the in-process
            // loop's own tick (the BG-launched process also starts the orchestrator).
            if (poll is { IsPaused.Value: false, PlatformEnabled.Value: true }
                && poll.Status != PollServiceStatus.Polling)
            {
                _ = await poll.PollOnceAsync().ConfigureAwait(false);
            }

            task.SetTaskCompleted(true);
        }
        catch
        {
            task.SetTaskCompleted(false);
        }
    }
}
