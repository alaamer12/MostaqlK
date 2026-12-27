using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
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
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallionCoordinator;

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
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null)
    {
        _maintenance = maintenance;
        _marshal = marshal;
        _featureFlags = featureFlags;
        _authorityBus = authorityBus;
        _medallionCoordinator = medallionCoordinator;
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
        var limiter = new TokenBucketRateLimiter(
            RateLimitRpm.From(PlainInt.From(Math.Max(1, _settings.Get(
                descriptor.Id,
                SettingsKeys.MaxRequestsPerMinute,
                descriptor.DefaultRequestsPerMinute.Primitive.Value)))),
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
        var poll = new PollService(discovery, diffEngine, queue, tracker, _projectRepository, status, limiter, _maintenance, profileCrawls, medallionCoordinator: _medallionCoordinator);

        var pool = new EnrichmentWorkerPool(queue, enrichmentService, tracker, _projectRepository, _ownerRepository, status, _notificationDispatcher, _maintenance, _bidderRepository, _featureFlags, _medallionCoordinator);

        // Seed the pool from the SYSTEM row before StartAsync spawns it. WorkerCount defaulted to 3
        // and only ever changed when someone opened the settings page, so an install that never
        // touched Settings ran a concurrency the settings screen had never claimed.
        pool.Reconfigure(PositiveInt.From(PlainInt.From(Math.Max(1, _settings.GetGlobal(
            SettingsKeys.MaxConcurrentDetailFetches, SourceCadence.DefaultParallelDetailFetches.Value)))));

        return new SourcePipeline(descriptor, status, queue, tracker, limiter, enrichmentService, poll, pool);
    }
}
