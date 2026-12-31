using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Flags;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// One bounded discovery→enrichment→notify cycle for OS-scheduled headless wakes
/// (<c>PollJobService</c> on Android, <c>BGAppRefreshTask</c> on iOS). Cold wakes start with
/// NO seeded pipeline state, so this helper replicates the <see cref="SourcePipelineOrchestrator.StartAll"/>
/// seeding (cadence clamp, query params, platform enablement), polls each enabled source once,
/// drains the discovery queue through the worker pool inside the OS time budget, and flushes
/// the notification grouper so alerts are not left waiting for the next EndOfMinute tick.
/// </summary>
public static class BoundedBackgroundCycle
{
    /// <summary>
    /// «No visible window» probe injected by the device composition root (<c>MauiProgram</c>,
    /// the only file allowed to touch MAUI APIs outside platform folders). Headless hosts —
    /// Engine.Tests links this file — leave it null and the check degrades to
    /// <see cref="CurrentPlatform.IsHeadless"/>, which is true exactly where no window can exist.
    /// </summary>
    public static Func<PlainBool>? NoVisibleWindowProbe { get; set; }

    /// <summary>
    /// Runs one bounded cycle. Returns immediately without network I/O when polling is paused,
    /// onboarding is incomplete, or no pipeline is enabled.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "BoundedBackgroundCycle.RunAsync")]
    public static async Task RunAsync(IServiceProvider services, TimeSpan budget, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var settings = services.GetService<ISettingsRepository>();
        var onboarding = services.GetService<OnboardingStateService>();
        var orchestrator = services.GetService<SourcePipelineOrchestrator>();

        // /ff kill-switch (fail-closed): ops.mobile.background_polling.enabled must be explicitly
        // ON via IMobileFeatureFacade to allow any OS-scheduled headless wake.
        var mobile = services.GetService<IMobileFeatureFacade>();
        if (mobile is null || !mobile.CanUseBackgroundPolling.Value)
        {
            return;
        }

        // CloudPush enforces 0 RPM local scraping: never run OS-scheduled local polling.
        var syncCoordinator = services.GetService<IMobileSyncModeCoordinator>();
        if (syncCoordinator is { ActiveMode: MobileSyncMode.CloudPush })
        {
            return;
        }

        if (settings is null || orchestrator is null
            || onboarding is null || !onboarding.IsCompleted.Value
            || !settings.GetGlobal(SettingsKeys.IsPollingActive, false))
        {
            return;
        }

        var lifecycle = services.GetService<AppLifecycleService>();
        var isHeadless = (NoVisibleWindowProbe?.Invoke() ?? CurrentPlatform.IsHeadless).Value;
        if (lifecycle is not null)
        {
            lifecycle.IsReadyToNotify = PlainBool.True;
            if (isHeadless)
            {
                lifecycle.IsInBackground = PlainBool.True;
            }
        }

        var enablement = services.GetService<PlatformEnablement>();
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budgetCts.CancelAfter(budget);
        var cycleToken = budgetCts.Token;

        // Seed the same per-pipeline configuration StartAll applies — a cold wake has none of it.
        foreach (var pipeline in orchestrator.All)
        {
            pipeline.Poll.PollIntervalSeconds = pipeline.Descriptor.ClampPollInterval(
                PollIntervalSeconds.From(PlainInt.From(settings.GetGlobal(SettingsKeys.PollIntervalSeconds, pipeline.Poll.PollIntervalSeconds.Primitive.Value))));
            pipeline.Poll.QueryParams = QueryString.From(PlainString.From(settings.Get(pipeline.Source, SettingsKeys.QueryParams, string.Empty)));
            if (enablement is not null)
            {
                orchestrator.SetPlatformEnabled(pipeline.Source, enablement.IsEnabled(pipeline.Source));
            }
        }

        // Fan out enabled source discovery concurrently inside the OS wake budget (warm-process safe).
        var pollTasks = orchestrator.All
            .Where(static p => p.Poll is { IsPaused.Value: false, PlatformEnabled.Value: true })
            .Select(async pipeline =>
            {
                try
                {
                    cycleToken.ThrowIfCancellationRequested();
                    _ = await pipeline.Poll.PollOnceAsync(cycleToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Budget expired mid-poll — expected on OS time-boxed wakes.
                }
            })
            .ToList();

        if (pollTasks.Count > 0)
        {
            await Task.WhenAll(pollTasks).ConfigureAwait(false);
        }

        // Bounded enrichment drain: start each enabled pool on the budget token so workers
        // stop when the OS window expires, then StopAsync to release them deterministically —
        // but only a pool this cycle actually started. A warm wake finds the app-owned pools
        // already running (StartAsync reports False); stopping those would cancel their
        // in-flight items AND Complete() their queue, killing live enrichment for good.
        var drainTasks = orchestrator.All
            .Where(static p => p.Poll is { PlatformEnabled.Value: true } && p.Queue.Count.Value > 0)
            .Select(async pipeline =>
            {
                var startedHere = false;
                try
                {
                    var start = await pipeline.Pool.StartAsync(cycleToken).ConfigureAwait(false);
                    startedHere = start.IsOk.Value && start.Value.Value;
                    // Queue.Count hits zero when a worker READS an item, not when it finishes:
                    // draining must also wait for the in-flight tracker to empty, or StopAsync
                    // cancels workers mid-fetch and the bounded cycle silently abandons work.
                    while ((pipeline.Queue.Count.Value > 0 || pipeline.Tracker.Snapshot().Count > 0)
                        && !cycleToken.IsCancellationRequested)
                    {
                        await Task.Delay(200, cycleToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Budget expired mid-drain — expected on OS time-boxed wakes.
                }
                finally
                {
                    if (startedHere)
                    {
                        try
                        {
                            await pipeline.Pool.StopAsync().ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            InteractionLogger.Fault(PlainString.From("BoundedBackgroundCycle.PoolStop"), ex);
                        }
                    }
                }
            })
            .ToList();

        try
        {
            await Task.WhenAll(drainTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Budget expired mid-drain — expected on OS time-boxed wakes.
        }

        // Never leave grouped notifications waiting for the next EndOfMinute boundary:
        // the OS may kill the process before that timer ever fires.
        try
        {
            services.GetService<NotificationGrouper>()?.FlushNow();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("BoundedBackgroundCycle.GrouperFlush"), ex);
        }
    }
}
