using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class EngineRuntimeArchitectureTests
{
    [Fact]
    public async Task Reserved_discovery_permit_is_consumed_once_by_the_actual_send()
    {
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(2)), paceRequests: PlainBool.False);

        await rate.WaitForDiscoveryAsync(CancellationToken.None);
        await rate.WaitAsync(SourceRequestKind.Discovery);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rate.WaitAsync(SourceRequestKind.Discovery, cancellation.Token));
    }

    [Fact]
    public async Task Every_work_send_including_retries_requires_another_permit()
    {
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(2)), paceRequests: PlainBool.False);

        await rate.WaitForWorkAsync(CancellationToken.None);
        await rate.WaitAsync(SourceRequestKind.Work);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rate.WaitAsync(SourceRequestKind.Work, cancellation.Token));
    }

    [Fact]
    public async Task Discovery_and_work_share_one_per_source_spacing_clock()
    {
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(28)), paceRequests: PlainBool.True);
        await rate.WaitAsync(SourceRequestKind.Work);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rate.WaitAsync(SourceRequestKind.Discovery, cancellation.Token));
    }

    [Fact]
    public void Reopened_project_uses_the_reopen_anchor_for_day_60_settling()
    {
        var now = DateTimeOffset.UtcNow;
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));
        var previous = new WorkLease(
            WorkItemId.From(PlainLong.From(1)),
            NafezlySource.Instance.Id,
            SiteProjectId.From(PlainLong.From(100)),
            IngestionWorkKind.Lifecycle,
            WorkLane.Discovery,
            NonNegativeInt.From(PlainInt.From(1)),
            FencingToken.From(PlainString.From("token")),
            nowUtc,
            UtcTimestamp.From(UtcInstant.From(now.AddDays(-90))),
            UtcTimestamp.From(UtcInstant.From(now.AddHours(-1))),
            NonEmptyString.From(PlainString.From("synthetic-open")),
            ProposalCount.From(PlainInt.From(3)),
            TrackingState.Active,
            NonNegativeInt.Zero,
            NonNegativeInt.Zero);
        var observed = new ProjectDetails
        {
            Source = NafezlySource.Instance.Id,
            ProjectId = SiteProjectId.From(PlainLong.From(100)),
            ProjectStatus = ProjectStatusText.From(PlainString.From("synthetic-open")),
            ProposalCount = ProposalCount.From(PlainInt.From(3)),
        };

        var decision = LifecyclePolicy.Compute(
            NafezlySource.Instance,
            previous,
            observed,
            nowUtc,
            dueCount: NonNegativeInt.Zero);

        Assert.Equal(TrackingState.Active, decision.State);
        Assert.Null(decision.CloseReason);

        var expired = LifecyclePolicy.Compute(
            NafezlySource.Instance,
            previous with { ReopenedAtUtc = UtcTimestamp.From(UtcInstant.From(now.AddDays(-61))) },
            observed,
            nowUtc,
            dueCount: NonNegativeInt.Zero);
        Assert.Equal(TrackingState.Settled, expired.State);
        Assert.Equal(NonEmptyString.From(PlainString.From("Expired_60d")), expired.CloseReason);
    }

    [Fact]
    public void Completed_projects_pass_through_audit_and_watcher_before_settling()
    {
        var now = DateTimeOffset.UtcNow;
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));
        var descriptor = NafezlySource.Instance;
        var observed = new ProjectDetails
        {
            Source = descriptor.Id,
            ProjectId = SiteProjectId.From(PlainLong.From(101)),
            ProjectStatus = ProjectStatusText.From(descriptor.Profile.CompletedStatusText),
            ProposalCount = ProposalCount.From(PlainInt.From(3)),
        };

        var audit = LifecyclePolicy.Compute(descriptor, Lease(now.AddDays(-1)), observed, nowUtc, NonNegativeInt.Zero);
        var watcher = LifecyclePolicy.Compute(descriptor, Lease(now.AddDays(-30)), observed, nowUtc, NonNegativeInt.Zero);
        var settled = LifecyclePolicy.Compute(descriptor, Lease(now.AddDays(-61)), observed, nowUtc, NonNegativeInt.Zero);

        Assert.Equal(TrackingState.PostCloseAudit, audit.State);
        Assert.Equal(TrackingState.CompletionWatcher, watcher.State);
        Assert.Equal(TrackingState.Settled, settled.State);
        Assert.Equal(NonEmptyString.From(PlainString.From("Completed")), settled.CloseReason);

        WorkLease Lease(DateTimeOffset firstObserved) => new(
            WorkItemId.From(PlainLong.From(1)),
            descriptor.Id,
            SiteProjectId.From(PlainLong.From(101)),
            IngestionWorkKind.Lifecycle,
            WorkLane.Discovery,
            NonNegativeInt.From(PlainInt.From(1)),
            FencingToken.From(PlainString.From("token")),
            nowUtc,
            UtcTimestamp.From(UtcInstant.From(firstObserved)),
            null,
            observed.ProjectStatus?.Primitive,
            ProposalCount.From(PlainInt.From(3)),
            TrackingState.Active,
            NonNegativeInt.Zero,
            NonNegativeInt.Zero);
    }

    [Fact]
    public async Task Runtime_collection_registers_each_controller_at_the_http_boundary()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var settings = new MemorySettings();
        var factory = new RecordingPolicyFactory();
        var runtimes = new SourceRuntimeCollection(
            registry,
            new AdminOptions { HangfireWorkerCount = 2 },
            settings,
            httpClientPolicyFactory: factory);

        foreach (var descriptor in registry.All)
        {
            var runtime = runtimes.For(descriptor.Id);
            Assert.Same(runtime.Rate, factory.Gates[descriptor.Id]);
            await runtime.Rate.WaitForDiscoveryAsync(CancellationToken.None);
            Assert.Equal(SourceRequestKind.Discovery, factory.GetCurrentRequestKind(descriptor.Id));
        }
    }

    private sealed class MemorySettings : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, object>> _sources = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, SettingKey key, T fallback)
            => _sources.TryGetValue(source.ToString(), out var values) && values.TryGetValue(key.ToString(), out var value)
                ? (T)value
                : fallback;

        public void Set<T>(SourceId source, SettingKey key, T value)
        {
            if (!_sources.TryGetValue(source.ToString(), out var values))
            {
                values = new Dictionary<string, object>(StringComparer.Ordinal);
                _sources[source.ToString()] = values;
            }

            values[key.ToString()] = value!;
        }

        public PlainBool Contains(SourceId source, SettingKey key)
            => PlainBool.From(_sources.TryGetValue(source.ToString(), out var values) && values.ContainsKey(key.ToString()));

        public T GetGlobal<T>(SettingKey key, T fallback)
            => _global.TryGetValue(key.ToString(), out var value) ? (T)value : fallback;

        public void SetGlobal<T>(SettingKey key, T value) => _global[key.ToString()] = value!;

        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(_global.ContainsKey(key.ToString()));
    }

    private sealed class RecordingPolicyFactory : IHttpClientPolicyFactory
    {
        public Dictionary<SourceId, ISourceRequestGate> Gates { get; } = [];
        private SourceRequestKind _kind = SourceRequestKind.Work;

        public HttpClient Create(ISourceDescriptor descriptor) => throw new InvalidOperationException("Not used by this test.");
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) => throw new InvalidOperationException("Not used by this test.");
        public void RegisterRequestGate(SourceId source, ISourceRequestGate gate) => Gates[source] = gate;
        public ISourceRequestGate? GetRequestGate(SourceId source) => Gates.GetValueOrDefault(source);
        public void SetCurrentRequestKind(SourceId source, SourceRequestKind kind) => _kind = kind;
        public SourceRequestKind GetCurrentRequestKind(SourceId source) => _kind;
    }
}
