using Android.App;
using Android.App.Job;
using Android.Content;
using Android.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core;
using MostaqlK.Features.Flags;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Background;

/// <summary>
/// Android Store-compliant periodic polling job (<see cref="JobScheduler"/>, 15-minute minimum OS
/// floor — zero external NuGet dependencies). Active when <c>MobileBackgroundMode.StoreCompliant</c>
/// is selected instead of the sideloaded <see cref="PollForegroundService"/>.
/// </summary>
[Register(nameof(MostaqlK) + "." + nameof(Background) + "." + nameof(PollJobService))]
public class PollJobService : JobService
{
    /// <summary>Stable job identifier for periodic store-compliant background checks.</summary>
    public const int JobId = 0x4D4F5F4A; // "MOST_J"

    /// <summary>Android's hard minimum periodic interval (15 minutes).</summary>
    public static readonly TimeSpan MinimumPeriodicInterval = TimeSpan.FromMinutes(15);

    private CancellationTokenSource? _jobCts;

    /// <summary>Schedules the periodic job when not already scheduled.</summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "JobScheduler scheduling failure logged via InteractionLogger.Fault")]
    public static void Schedule(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var mobile = IPlatformApplication.Current?.Services?.GetService<IMobileFeatureFacade>();
            if (mobile is null || !mobile.CanUseBackgroundPolling.Value)
            {
                return;
            }

            var scheduler = context.GetSystemService(Context.JobSchedulerService)?.JavaCast<JobScheduler>();
            if (scheduler is null)
            {
                return;
            }

            var jobClass = Java.Lang.Class.FromType(typeof(PollJobService));
            if (jobClass is null)
            {
                return;
            }

            var component = new Android.Content.ComponentName(context, jobClass);
            var builder = new JobInfo.Builder(JobId, component);
            builder.SetRequiredNetworkType(NetworkType.Any);
            builder.SetPeriodic((long)MinimumPeriodicInterval.TotalMilliseconds);
            builder.SetPersisted(false);
            var info = builder.Build();
            if (info is null)
            {
                return;
            }

            _ = scheduler.Schedule(info);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollJobService.Schedule"), ex);
        }
    }

    /// <summary>Cancels any scheduled store-compliant periodic polling job.</summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "JobScheduler cancel failure logged via InteractionLogger.Fault")]
    public static void Cancel(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var scheduler = context.GetSystemService(Context.JobSchedulerService)?.JavaCast<JobScheduler>();
            scheduler?.Cancel(JobId);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollJobService.Cancel"), ex);
        }
    }

    /// <inheritdoc />
    public override bool OnStartJob(JobParameters? @params)
    {
        if (@params is null)
        {
            return false;
        }

        var mobile = IPlatformApplication.Current?.Services?.GetService<IMobileFeatureFacade>();
        if (mobile is null || !mobile.CanUseBackgroundPolling.Value)
        {
            return false;
        }

        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _jobCts = new CancellationTokenSource();
        var cts = _jobCts;

        _ = RunPollCycleAsync(@params, cts.Token);
        return true;
    }

    /// <inheritdoc />
    public override bool OnStopJob(JobParameters? @params)
    {
        _jobCts?.Cancel();
        return true;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Periodic poll job fault logged and rescheduled via JobFinished")]
    private async Task RunPollCycleAsync(JobParameters jobParams, CancellationToken cancellationToken)
    {
        var reschedule = false;
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var onboarding = services?.GetService<OnboardingStateService>();
            var orchestrator = services?.GetService<SourcePipelineOrchestrator>();

            if (onboarding is { IsCompleted.Value: true } && orchestrator is not null)
            {
                var lifecycle = services?.GetService<AppLifecycleService>();
                if (lifecycle is not null)
                {
                    // Cold OS wakes are headless: mark background + notify-eligible BEFORE the
                    // cycle so AndroidNotificationSender does not drop every alert.
                    lifecycle.IsInBackground = PlainBool.True;
                    lifecycle.IsReadyToNotify = PlainBool.True;
                }

                // Shared bounded cycle: honors IsPollingActive, seeds cadence/query/enablement,
                // polls once per enabled source, drains enrichment, and flushes the grouper.
                await BoundedBackgroundCycle.RunAsync(
                    services!, TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException ex)
        {
            InteractionLogger.Mark(PlainString.From("PollJobService.Cancelled"), PlainString.From("S"), new { error = ex.GetType().Name });
            reschedule = true;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("PollJobService.RunPollCycle"), ex);
            reschedule = true;
        }
        finally
        {
            JobFinished(jobParams, reschedule);
        }
    }
}
