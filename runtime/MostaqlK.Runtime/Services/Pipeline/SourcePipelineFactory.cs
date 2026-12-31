using MostaqlK.Core;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Pipeline.DiffEngine;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
// The namespace MostaqlK.Services.Pipeline.WorkerPool shadows the class of the same name
// from inside this namespace, so the pool type needs an explicit alias.
using EnrichmentWorkerPool = MostaqlK.Services.Pipeline.WorkerPool.WorkerPool;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Abstract factory: given one source's descriptor + discovery/enrichment pair, assembles a
/// complete <see cref="SourcePipeline"/> with entirely private instances (queue, tracker,
/// rate budget, diff providers, poll loop, worker pool, status). Nothing here knows which
/// website it wired — every literal comes from the descriptor or the module services.
/// </summary>
public sealed class SourcePipelineFactory
{
    private readonly IProjectRepository _projectRepository;
    private readonly IOwnerRepository _ownerRepository;
    private readonly IProjectBidderRepository _bidderRepository;
    private readonly AssetDownloadService _assetDownloadService;
    private readonly INotificationDispatcher _notificationDispatcher;
    private readonly SourceRegistry _registry;
    private readonly ISettingsRepository _settings;
    private readonly Action<Action>? _marshal;
    private readonly Action? _maintenance;
    private readonly IFeatureFlagEvaluator? _featureFlags;
    private readonly IAuthorityBus? _authorityBus;
    private readonly EffectiveConfigResolver? _boundsResolver;
    private readonly FeatureSurface _surface;
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallionCoordinator;
    private readonly FlowCoordinator? _flowCoordinator;
    private readonly TimeProvider _clock;
    private readonly Func<IReadOnlyList<(SourceProjectId ProjectId, ProjectSummary Summary)>, CancellationToken, Task<Result<PlainBool>>>? _commitDiscoveryBatchAsync;

    /// <summary>v4 R2.8: the append-only own-profile store, shared by every pipeline but written to
    /// per source, because the row carries the source id.</summary>
    private readonly IProfileSnapshotRepository _snapshotRepository;

    /// <summary>One read per source that ships one; the factory selects by id, never by name.</summary>
    private readonly ISourceProfileRead[] _profileReads;

    public SourcePipelineFactory(
        IProjectRepository projectRepository,
        IOwnerRepository ownerRepository,
        IProjectBidderRepository bidderRepository,
        AssetDownloadService assetDownloadService,
        INotificationDispatcher notificationDispatcher,
        SourceRegistry registry,
        ISettingsRepository settings,
        IProfileSnapshotRepository snapshotRepository,
        IEnumerable<ISourceProfileRead> profileReads,
        Action<Action>? marshal = null,
        Action? maintenance = null,
        IFeatureFlagEvaluator? featureFlags = null,
        IAuthorityBus? authorityBus = null,
        EffectiveConfigResolver? boundsResolver = null,
        FeatureSurface surface = FeatureSurface.MauiDesktop,
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null,
        TimeProvider? clock = null,
        Func<IReadOnlyList<(SourceProjectId ProjectId, ProjectSummary Summary)>, CancellationToken, Task<Result<PlainBool>>>? commitDiscoveryBatchAsync = null,
        FlowCoordinator? flowCoordinator = null)
    {
        _maintenance = maintenance;
        _marshal = marshal;
        _featureFlags = featureFlags;
        _authorityBus = authorityBus;
        _boundsResolver = boundsResolver;
        _surface = surface;
        _medallionCoordinator = medallionCoordinator;
        _flowCoordinator = flowCoordinator;
        _clock = clock ?? TimeProvider.System;
        _commitDiscoveryBatchAsync = commitDiscoveryBatchAsync;
        _projectRepository = projectRepository;
        _ownerRepository = ownerRepository;
        _bidderRepository = bidderRepository;
        _assetDownloadService = assetDownloadService;
        _notificationDispatcher = notificationDispatcher;
        _registry = registry;
        _settings = settings;
        _snapshotRepository = snapshotRepository;
        _profileReads = profileReads.ToArray();
    }

    public SourcePipeline Create(ISourceDescriptor descriptor, ISourceDiscovery discovery, ISourceEnrichment enrichment)
    {
        var status = new SourcePipelineStatus(descriptor.Id, _registry, _marshal);
        var queue = new DiscoveryQueue();
        var tracker = new InFlightTracker();

        // Rate budget is a PER-PLATFORM fact (each pipeline owns a private limiter, so requests spent
        // on one site are irrelevant to another); the spacing policy is a SYSTEM fact (how strictly the
        // app behaves anywhere). See ISourceSettingsContribution's scope rulings.
        // ADR-0021: when a bounds resolver is wired, the stored RPM and worker count are
        // clamped through the six-layer intersection (System→Source→Surface→Channel×Env→Plan→User)
        // instead of the old Math.Max(1, …) floor that honored any stored value. Provenance
        // (ClampedBySafety/Surface/Plan) is available on the resolution for settings UI.
        var requestedRpm = _settings.Get(
            descriptor.Id,
            SettingsKeys.MaxRequestsPerMinute,
            descriptor.DefaultRequestsPerMinute.Primitive.Value);
        var effectiveRpm = _boundsResolver is null
            ? Math.Max(1, requestedRpm)
            : _boundsResolver.Resolve(BoundsRequest(
                SettingsKeys.MaxRequestsPerMinute, requestedRpm, descriptor.Id,
                ConfigBoundDirection.LowerIsSafer)).Effective.Value;
        var limiter = new TokenBucketRateLimiter(
            RateLimitRpm.From(PlainInt.From(Math.Max(1, effectiveRpm))),
            PlainBool.From(_settings.GetGlobal(SettingsKeys.SafeRequests, true)));

        var enrichmentService = new EnrichmentService(enrichment, limiter, _assetDownloadService)
        {
            // Per-source IncludeAssets setting (Task: mobile wiring plan 0.4) — without this seed
            // every pipeline ran with DownloadAssets=false regardless of the stored preference.
            DownloadAssets = PlainBool.From(_settings.Get(descriptor.Id, SettingsKeys.IncludeAssets, false)),
        };
        var diffEngine = new DiffEngine.DiffEngine(new SqliteCommittedProvider(_projectRepository), new InFlightSetProvider(tracker));

        // PollService's own default (30s) is the untouched-install cadence and matches the system
        // row's DefaultLiteral; StartAll overwrites it with whatever is stored, floored by the
        // descriptor's MinSafePollIntervalSeconds.
        // v4 R2.8: this pipeline's own-profile read, if its source ships one. Matched by source id
        // rather than by name — the factory holds a collection and selects, which is how shared
        // pipeline code stays source-blind while still wiring a per-site capability.
        var profileRead = _profileReads.FirstOrDefault(r => r.Source == descriptor.Id);
        var profileCrawls = new ProfileCrawlRunner(
            profileRead,
            _snapshotRepository,
            NonNegativeInt.From(PlainInt.From(Math.Max(0, descriptor.ProfileReadMinIntervalMinutes.Value))),
            featureFlags: _featureFlags,
            authorityBus: _authorityBus);
        var poll = new PollService(
            discovery,
            diffEngine,
            queue,
            tracker,
            _projectRepository,
            status,
            limiter,
            _maintenance,
            profileCrawls,
            clock: _clock,
            medallionCoordinator: _medallionCoordinator,
            commitDiscoveryBatchAsync: _commitDiscoveryBatchAsync);

        var pool = new EnrichmentWorkerPool(
            queue,
            enrichmentService,
            tracker,
            _projectRepository,
            _ownerRepository,
            status,
            _notificationDispatcher,
            _maintenance,
            _bidderRepository,
            _featureFlags,
            _medallionCoordinator,
            _authorityBus,
            _clock);

        // Seed the pool from the SYSTEM row before StartAsync spawns it. WorkerCount defaulted to 3
        // and only ever changed when someone opened the settings page, so an install that never
        // touched Settings ran a concurrency the settings screen had never claimed.
        var requestedFetches = _settings.GetGlobal(
            SettingsKeys.MaxConcurrentDetailFetches, SourceCadence.DefaultParallelDetailFetches.Value);
        var effectiveFetches = _boundsResolver is null
            ? Math.Max(1, requestedFetches)
            : _boundsResolver.Resolve(BoundsRequest(
                SettingsKeys.MaxConcurrentDetailFetches, requestedFetches, descriptor.Id,
                ConfigBoundDirection.LowerIsSafer)).Effective.Value;
        pool.Reconfigure(PositiveInt.From(PlainInt.From(Math.Max(1, effectiveFetches))));

        return new SourcePipeline(descriptor, status, queue, tracker, limiter, enrichmentService, poll, pool);
    }

    /// <summary>
    /// Creates a unified <see cref="FlowRequestGate"/> bound to <paramref name="source"/> when a
    /// <see cref="FlowCoordinator"/> is wired into this factory (optional until Phase 5 retires legacy gates).
    /// </summary>
    public FlowRequestGate? CreateRequestGate(SourceId source) =>
        _flowCoordinator is null ? null : new FlowRequestGate(_flowCoordinator, source);

    private ConfigResolutionRequest BoundsRequest(
        SettingKey key, int requested, SourceId source, ConfigBoundDirection direction) =>
        new(
            key,
            PlainInt.From(requested),
            _surface,
            ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
            EnvironmentContext.Mode,
            source,
            Entitlement: null,
            direction);
}
