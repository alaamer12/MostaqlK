using Hangfire;
using Hangfire.Common;
using Microsoft.Extensions.Logging;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Jobs;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Hangfire;

public static class JobRegistry
{
    public const string PipelineDispatcherKey = "mostaqlk-admin-pipeline-dispatcher";
    public const string LifecycleRePollerDispatcherKey = "mostaqlk-admin-lifecycle-repoller-dispatcher";
    public const string ParquetArchiveKey = "mostaqlk-admin-parquet-archive";
    public const string DatabaseMaintenanceKey = "mostaqlk-admin-database-maintenance";
    public const string AnomalyAndRollupKey = "mostaqlk-admin-anomaly-and-rollup";
    public const string HealthAndDiskGuardKey = "mostaqlk-admin-health-and-disk-guard";
    public const string QueryDiscoveryKey = "mostaqlk-admin-query-discovery";
    public const string PipelineQueue = "pipeline";
    public const string AnalyticsQueue = "analytics";
    public const string MaintenanceQueue = "maintenance";
    public const string EveryMinuteUtcCron = "* * * * *";

    /// <summary>The Admin's own heartbeat: one tick a minute, raised per source by its descriptor floor.</summary>
    private const int HeartbeatSeconds = 60;

    /// <summary>Cron minute steps that never leave a gap shorter than an hour's roll-over.</summary>
    private static readonly int[] MinuteSteps = [1, 2, 3, 4, 5, 6, 10, 12, 15, 20, 30, 60];

    private static readonly int[] HourSteps = [1, 2, 3, 4, 6, 8, 12, 24];

    /// <summary>Default cadence for the saved-search query poller (per-query floor is 5 min).</summary>
    public const string DefaultQueryPollCron = AdminOptions.DefaultQueryPollCron;

    public static void RegisterRecurringJobs(
        IRecurringJobManager recurringJobs,
        SourceRegistry sources,
        ILogger? logger = null,
        string? queryPollCron = null)
    {
        ArgumentNullException.ThrowIfNull(recurringJobs);
        ArgumentNullException.ThrowIfNull(sources);
        var options = new RecurringJobOptions
        {
            TimeZone = TimeZoneInfo.Utc,
            MisfireHandling = MisfireHandlingMode.Ignorable,
        };

        // One dispatcher pair PER SOURCE, on that source's own floor, instead of one all-source
        // minute tick: a site whose descriptor tolerates less often must not be polled every minute
        // just because the heartbeat is. The aggregate keys are removed so a build that registered
        // them keeps no every-minute all-source job behind.
        recurringJobs.RemoveIfExists(PipelineDispatcherKey);
        recurringJobs.RemoveIfExists(LifecycleRePollerDispatcherKey);
        foreach (var descriptor in sources.All)
        {
            var cron = RecurringCronFor(descriptor);
            Register(
                $"{PipelineDispatcherKey}:{descriptor.Id.ToString()}",
                Job.FromExpression<PipelineJobs>(job => job.PipelineDispatcher(null!, null, descriptor.Id.ToString(), CancellationToken.None), PipelineQueue),
                cron.Value);
            Register(
                $"{LifecycleRePollerDispatcherKey}:{descriptor.Id.ToString()}",
                Job.FromExpression<PipelineJobs>(job => job.LifecycleRePollerDispatcher(null!, null, descriptor.Id.ToString(), CancellationToken.None), PipelineQueue),
                cron.Value);
        }

        Register(
            ParquetArchiveKey,
            Job.FromExpression<AnalyticsJobs>(job => job.ParquetArchiveAsync(CancellationToken.None), AnalyticsQueue),
            "0 3 * * *");
        Register(
            DatabaseMaintenanceKey,
            Job.FromExpression<AnalyticsJobs>(job => job.MaintainDatabaseAsync(CancellationToken.None), MaintenanceQueue),
            "0 */6 * * *");
        Register(
            AnomalyAndRollupKey,
            Job.FromExpression<AnalyticsJobs>(job => job.RefreshRollupsAsync(CancellationToken.None), AnalyticsQueue),
            "5 * * * *");
        Register(
            HealthAndDiskGuardKey,
            Job.FromExpression<AnalyticsJobs>(job => job.CheckHealthAndDiskAsync(CancellationToken.None), MaintenanceQueue),
            "*/30 * * * *");
        Register(
            QueryDiscoveryKey,
            Job.FromExpression<QueryDiscoveryJobs>(job => job.QueryDiscoveryDispatcher(null!, CancellationToken.None), PipelineQueue),
            string.IsNullOrWhiteSpace(queryPollCron) ? DefaultQueryPollCron : queryPollCron);

        void Register(string key, Job job, string cron)
        {
            logger?.LogInformation("Registering Hangfire recurring job {JobKey}.", key);
            recurringJobs.AddOrUpdate(key, job, cron, options);
            logger?.LogInformation("Registered Hangfire recurring job {JobKey}.", key);
        }
    }

    /// <summary>
    /// The source's declared minimum safe poll interval (<see cref="SourceCadence.ClampPollInterval"/>
    /// of the Admin heartbeat) as the closest cron schedule that never ticks sooner than it. Steps are
    /// rounded up to a divisor of their field, because <c>*/7</c> on minutes restarts on the hour and
    /// would leave a four-minute gap.
    /// </summary>
    public static NonEmptyString RecurringCronFor(ISourceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var seconds = descriptor.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(HeartbeatSeconds))).Primitive.Value;
        if (seconds <= 60)
        {
            return NonEmptyString.From(PlainString.From(EveryMinuteUtcCron));
        }

        if (seconds < 3600)
        {
            var minutes = RoundUpToStep((seconds + 59) / 60, MinuteSteps);
            return NonEmptyString.From(PlainString.From(minutes >= 60 ? "0 * * * *" : $"*/{minutes} * * * *"));
        }

        var hours = RoundUpToStep((seconds + 3599) / 3600, HourSteps);
        return NonEmptyString.From(PlainString.From(hours >= 24 ? "0 0 * * *" : $"0 */{hours} * * *"));
    }

    private static int RoundUpToStep(int value, IReadOnlyList<int> steps)
    {
        return steps.Where(step => step >= value).DefaultIfEmpty(steps[^1]).First();
    }
}
