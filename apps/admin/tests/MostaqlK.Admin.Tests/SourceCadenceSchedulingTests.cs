using Hangfire;
using Hangfire.Common;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// The Admin's scheduler must derive its cadence and its request rate from what each source's
/// descriptor declares, the way the desktop pipeline already does — otherwise a site whose module
/// documents a slower tolerance or a lower throttle is polled at the heartbeat regardless.
/// </summary>
public sealed class SourceCadenceSchedulingTests
{
    [Theory]
    [InlineData(10, "* * * * *")]      // Mostaql's floor: the Admin heartbeat is already slower.
    [InlineData(60, "* * * * *")]      // Nafezly's floor: unchanged, so nothing slows down.
    [InlineData(45, "* * * * *")]      // A floor below the heartbeat cannot make the tick faster.
    [InlineData(90, "*/2 * * * *")]    // rounded UP — */1 would still tick every minute.
    [InlineData(900, "*/15 * * * *")]  // 15 divides the hour, so no short gap on roll-over.
    [InlineData(3600, "0 */1 * * *")]
    public void Recurring_cron_derives_from_the_sources_declared_floor(int minSafeSeconds, string expected)
    {
        Assert.Equal(expected, JobRegistry.RecurringCronFor(new FloorSource(SourceId.From(PlainString.From("floorsrc")), minSafeSeconds)));
    }

    [Fact]
    public void Every_registered_source_gets_its_own_dispatcher_pair()
    {
        var slow = new FloorSource(SourceId.From(PlainString.From("slowsite")), 900);
        var registry = new SourceRegistry([MostaqlSource.Instance, slow]);
        var manager = new RecordingRecurringJobManager();

        JobRegistry.RegisterRecurringJobs(manager, registry);

        Assert.Equal(
            JobRegistry.EveryMinuteUtcCron,
            manager.Crons[$"{JobRegistry.PipelineDispatcherKey}:mostaql"]);
        Assert.Equal(
            JobRegistry.EveryMinuteUtcCron,
            manager.Crons[$"{JobRegistry.LifecycleRePollerDispatcherKey}:mostaql"]);

        // The point of the fix: a source that declares a slower floor is not polled on every tick.
        Assert.Equal(4, TicksPerHour(manager.Crons[$"{JobRegistry.PipelineDispatcherKey}:slowsite"]));
        Assert.Equal(60, TicksPerHour(manager.Crons[$"{JobRegistry.PipelineDispatcherKey}:mostaql"]));

        // Each job dispatches its own source only, and the aggregate keys a previous build registered
        // are removed, so no every-minute all-source job survives the upgrade.
        Assert.Equal("slowsite", (string?)manager.Jobs[$"{JobRegistry.PipelineDispatcherKey}:slowsite"].Args[2]);
        Assert.Equal("mostaql", (string?)manager.Jobs[$"{JobRegistry.PipelineDispatcherKey}:mostaql"].Args[2]);
        Assert.Contains(JobRegistry.PipelineDispatcherKey, manager.Removed);
        Assert.Contains(JobRegistry.LifecycleRePollerDispatcherKey, manager.Removed);
    }

    [Fact]
    public async Task Two_source_ticks_in_one_minute_do_not_share_one_durable_run_key()
    {
        var recorder = new RecordingDispatcher();
        var jobs = new PipelineJobs(recorder);

        await jobs.PipelineDispatcher(null, null, MostaqlSource.Instance.Id.ToString(), CancellationToken.None);
        await jobs.PipelineDispatcher(null, null, NafezlySource.Instance.Id.ToString(), CancellationToken.None);
        await jobs.LifecycleRePollerDispatcher(null, null, MostaqlSource.Instance.Id.ToString(), CancellationToken.None);
        await jobs.LifecycleRePollerDispatcher(null, null, NafezlySource.Instance.Id.ToString(), CancellationToken.None);

        // The recurring run key is generated per minute, so it has to carry the source: two per-source
        // ticks in the same minute would otherwise fight over one job_runs row and one would skip.
        Assert.Equal(4, recorder.RunKeys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Operator_rpm_is_bounded_by_the_sources_own_ceiling()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageKey, new AdminRuntimeSettings { SteadyMaxRpm = 28 });
        repository.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 28);
        repository.Set(NafezlySource.Instance.Id, SettingsKeys.MaxRequestsPerMinute, 28);

        using var runtimes = new SourceRuntimeCollection(
            new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]),
            new AdminOptions { HangfireWorkerCount = 2 },
            repository,
            runtimeSettings: new AdminRuntimeSettingsState(repository));

        // The ceiling is a default interface member, so it is read through the contract the runtime
        // itself reads it through.
        ISourceDescriptor nafezly = NafezlySource.Instance;
        Assert.Equal(nafezly.MaxRequestsPerMinute, runtimes.For(nafezly.Id).Rate.EffectiveRpm);
        Assert.Equal(28, runtimes.For(SourceId.Mostaql).Rate.EffectiveRpm);
    }

    /// <summary>Cron ticks per hour, counted the way a five-field minute expression reads.</summary>
    private static int TicksPerHour(string cron)
    {
        var minuteField = cron.Split(' ')[0];
        if (minuteField == "*")
        {
            return 60;
        }

        if (minuteField.StartsWith("*/", StringComparison.Ordinal))
        {
            return 60 / int.Parse(minuteField[2..]);
        }

        return 1;
    }

    /// <summary>A synthetic source that overrides only how often its site tolerates being polled.</summary>
    private sealed class FloorSource(SourceId id, int minSafePollIntervalSeconds) : ISourceDescriptor
    {
        private static ISourceDescriptor Source => NafezlySource.Instance;

        public SourceId Id { get; } = id;
        public string DisplayNameAr => "Synthetic";
        public string DisplayNameLatin => "Synthetic";
        public string Domain => "example.invalid";
        public string RailGlyph => "س";
        public string RailIconImageName => $"icon_{Id.ToString()}";
        public string ToastBannerImageName => $"banner_{Id.ToString()}";
        public BrandTokenSet Brands => Source.Brands;
        public int MinSafePollIntervalSeconds => minSafePollIntervalSeconds;
        public int DefaultRequestsPerMinute => Source.DefaultRequestsPerMinute;
        public int MaxRequestsPerMinute => Source.MaxRequestsPerMinute;
        public string CurrencySuffix => Source.CurrencySuffix;
        public string? OwnerFallbackMeta => Source.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => Source.Capabilities;
        public ParseProfile Profile => Source.Profile;
        public SelectorMap Selectors => Source.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap => Source.SchemaMap;
        public string CookieSecretKey => Source.CookieSecretKey;
        public string? SessionCookieName => Source.SessionCookieName;
        public string LegacyCookieSecretKey => Source.LegacyCookieSecretKey;
        public string LegacyCookieEnvInlineVar => Source.LegacyCookieEnvInlineVar;
        public string LegacyCookieEnvFileVar => Source.LegacyCookieEnvFileVar;
        public string SettingsContainerId => "synthetic";
        public string UserAgent => Source.UserAgent;
        public string AcceptHeader => Source.AcceptHeader;
        public string AcceptLanguageHeader => Source.AcceptLanguageHeader;
        public long InternalIdBand => Source.InternalIdBand;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => Source.FilterFacets;
        public string BuildQueryFromFacets(IReadOnlyDictionary<string, IReadOnlyList<string>> selections) => Source.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<string, IReadOnlyList<string>> ParseFacetSelection(string? queryParams) => Source.ParseFacetSelection(queryParams);
        public string BuildListingUrl(string? queryParams) => Source.BuildListingUrl(queryParams);
        public string BuildProjectUrl(long siteProjectId) => Source.BuildProjectUrl(siteProjectId);
        public string BuildAbsoluteUrl(string pathOrUrl) => Source.BuildAbsoluteUrl(pathOrUrl);
        public bool IsSameSiteUrl(string url) => Source.IsSameSiteUrl(url);
    }

    private sealed class RecordingRecurringJobManager : IRecurringJobManager
    {
        public Dictionary<string, Job> Jobs { get; } = [];
        public Dictionary<string, string> Crons { get; } = [];
        public List<string> Removed { get; } = [];

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            Jobs[recurringJobId] = job;
            Crons[recurringJobId] = cronExpression;
        }

        public void Trigger(string recurringJobId) => throw new NotSupportedException();

        public void RemoveIfExists(string recurringJobId) => Removed.Add(recurringJobId);
    }

    private sealed class RecordingDispatcher : IIngestionJobDispatcher
    {
        public List<string> RunKeys { get; } = [];

        public Task ExecutePipelineAsync(string logicalRunKey, string? source, string? hangfireJobId, CancellationToken cancellationToken)
        {
            RunKeys.Add(logicalRunKey);
            return Task.CompletedTask;
        }

        public Task ExecuteLifecycleAsync(string logicalRunKey, string? source, string? hangfireJobId, CancellationToken cancellationToken)
        {
            RunKeys.Add(logicalRunKey);
            return Task.CompletedTask;
        }
    }

    private sealed class MemorySettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<SourceId, Dictionary<string, object>> _sources = [];

        public T Get<T>(SourceId source, string key, T fallback) =>
            _sources.TryGetValue(source, out var values) && values.TryGetValue(key, out var value)
                ? (T)value
                : fallback;

        public void Set<T>(SourceId source, string key, T value)
        {
            if (!_sources.TryGetValue(source, out var values))
            {
                values = new Dictionary<string, object>(StringComparer.Ordinal);
                _sources[source] = values;
            }

            values[key] = value!;
        }

        public bool Contains(SourceId source, string key) =>
            _sources.TryGetValue(source, out var values) && values.ContainsKey(key);

        public T GetGlobal<T>(string key, T fallback) =>
            _global.TryGetValue(key, out var value) ? (T)value : fallback;

        public void SetGlobal<T>(string key, T value) => _global[key] = value!;

        public bool ContainsGlobal(string key) => _global.ContainsKey(key);
    }
}
