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
    public void Recurring_cron_derives_from_the_sources_declared_floor(int minSafeSeconds, string expected) // boundary: xUnit MemberData supplies raw literals
    {
        Assert.Equal(expected, JobRegistry.RecurringCronFor(new FloorSource(SourceId.From(PlainString.From("floorsrc")), minSafeSeconds)).Value);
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
        Assert.Equal(4, recorder.RunKeys.Distinct().Count());
    }

    [Fact]
    public void Operator_rpm_is_bounded_by_the_sources_own_ceiling()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageSettingKey, new AdminRuntimeSettings { SteadyMaxRpm = 28 });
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
        Assert.Equal(nafezly.MaxRequestsPerMinute.Primitive.Value, runtimes.For(nafezly.Id).Rate.EffectiveRpm.Value);
        Assert.Equal(28, runtimes.For(SourceId.Mostaql).Rate.EffectiveRpm.Value);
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
        public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("Synthetic"));
        public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("Synthetic"));
        public DomainName Domain { get; } = DomainName.From(PlainString.From("example.invalid"));
        public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("س"));
        public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From($"icon_{id}"));
        public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From($"banner_{id}"));
        public BrandTokenSet Brands => Source.Brands;
        public PollIntervalSeconds MinSafePollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(minSafePollIntervalSeconds));
        public RateLimitRpm DefaultRequestsPerMinute => Source.DefaultRequestsPerMinute;
        public RateLimitRpm MaxRequestsPerMinute => Source.MaxRequestsPerMinute;
        public NonEmptyString CurrencySuffix => Source.CurrencySuffix;
        public NonEmptyString? OwnerFallbackMeta => Source.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => Source.Capabilities;
        public ParseProfile Profile => Source.Profile;
        public SelectorMap Selectors => Source.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap => Source.SchemaMap;
        public SecretKey CookieSecretKey => Source.CookieSecretKey;
        public CookieName? SessionCookieName => Source.SessionCookieName;
        public SecretKey? LegacyCookieSecretKey => Source.LegacyCookieSecretKey;
        public NonEmptyString LegacyCookieEnvInlineVar => Source.LegacyCookieEnvInlineVar;
        public NonEmptyString LegacyCookieEnvFileVar => Source.LegacyCookieEnvFileVar;
        public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("synthetic"));
        public NonEmptyString UserAgent => Source.UserAgent;
        public NonEmptyString AcceptHeader => Source.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => Source.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand => Source.InternalIdBand;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => Source.FilterFacets;
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => Source.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) => Source.ParseFacetSelection(queryParams);
        public HttpUrl BuildListingUrl(QueryString? queryParams) => Source.BuildListingUrl(queryParams);
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => Source.BuildProjectUrl(siteProjectId);
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) => Source.BuildCanonicalProjectUrl(siteProjectId, title);
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => Source.BuildAbsoluteUrl(pathOrUrl);
        public PlainBool IsSameSiteUrl(HttpUrl url) => Source.IsSameSiteUrl(url);
    }

    // boundary: Hangfire IRecurringJobManager overrides use raw-string job ids/cron expressions
    private sealed class RecordingRecurringJobManager : IRecurringJobManager
    {
        // boundary: Hangfire recurring-job ids are raw strings
        public Dictionary<string, Job> Jobs { get; } = [];
        // boundary: Hangfire recurring-job ids/cron expressions are raw strings
        public Dictionary<string, string> Crons { get; } = [];
        // boundary: Hangfire recurring-job ids are raw strings
        public List<string> Removed { get; } = [];

        // boundary: Hangfire IRecurringJobManager signature
        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            Jobs[recurringJobId] = job;
            Crons[recurringJobId] = cronExpression;
        }

        // boundary: Hangfire IRecurringJobManager signature
        public void Trigger(string recurringJobId) => throw new NotSupportedException();

        // boundary: Hangfire IRecurringJobManager signature
        public void RemoveIfExists(string recurringJobId) => Removed.Add(recurringJobId);
    }

    private sealed class RecordingDispatcher : IIngestionJobDispatcher
    {
        public List<OperationId> RunKeys { get; } = [];

        public Task ExecutePipelineAsync(OperationId logicalRunKey, SourceId? source, NonEmptyString? hangfireJobId, CancellationToken cancellationToken)
        {
            RunKeys.Add(logicalRunKey);
            return Task.CompletedTask;
        }

        public Task ExecuteLifecycleAsync(OperationId logicalRunKey, SourceId? source, NonEmptyString? hangfireJobId, CancellationToken cancellationToken)
        {
            RunKeys.Add(logicalRunKey);
            return Task.CompletedTask;
        }
    }

    private sealed class MemorySettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<SourceId, Dictionary<string, object>> _sources = [];

        public T Get<T>(SourceId source, SettingKey key, T fallback) =>
            _sources.TryGetValue(source, out var values) && values.TryGetValue(key.ToString(), out var value)
                ? (T)value
                : fallback;

        public void Set<T>(SourceId source, SettingKey key, T value)
        {
            if (!_sources.TryGetValue(source, out var values))
            {
                values = new Dictionary<string, object>(StringComparer.Ordinal);
                _sources[source] = values;
            }

            values[key.ToString()] = value!;
        }

        public PlainBool Contains(SourceId source, SettingKey key) =>
            PlainBool.From(_sources.TryGetValue(source, out var values) && values.ContainsKey(key.ToString()));

        public T GetGlobal<T>(SettingKey key, T fallback) =>
            _global.TryGetValue(key.ToString(), out var value) ? (T)value : fallback;

        public void SetGlobal<T>(SettingKey key, T value) => _global[key.ToString()] = value!;

        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(_global.ContainsKey(key.ToString()));
    }
}
