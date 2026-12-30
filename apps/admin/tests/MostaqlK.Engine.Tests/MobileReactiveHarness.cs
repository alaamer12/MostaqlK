using System.Collections.Concurrent;
using System.Net.Http;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Runtime.Authority;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Clocks;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// The RX-suite app stack: real SQLite (TestDatabase v16), real pipeline factory +
/// orchestrator + poll/worker loops, real feed store + bridge + authority bus +
/// notification dispatcher. Fakes exist only at unmanaged ports. Poll loops are
/// parked (paused + 1h cadence) so tests drive <see cref="IPollService.PollOnceAsync"/>
/// deterministically while the worker pools still drain their queues live.
/// </summary>
internal sealed class MobileReactiveHarness : IDisposable
{
    private readonly CancellationTokenSource _loopCts = new();
    private readonly NotificationGrouper _grouper;
    private readonly RecordingNotificationSender _sender;

    private MobileReactiveHarness(
        TestDatabase db,
        SourceRegistry registry,
        MemorySettingsRepository settings,
        InProcessAuthorityBus bus,
        PlatformEnablement enablement,
        GlobalAppStatusService globalStatus,
        ProjectRepository projects,
        OwnerRepository owners,
        ProjectBidderRepository bidders,
        ProfileSnapshotRepository snapshots,
        SavedProjectRepository savedProjects,
        SavedProjectsStore saved,
        NotificationDispatcher dispatcher,
        SourceFeedStore feedStore,
        SourcePipelineOrchestrator orchestrator,
        PipelineStoreBridge bridge,
        FakeSourceDiscovery mostaqlDiscovery,
        FakeSourceEnrichment mostaqlEnrichment,
        FakeSourceDiscovery nafezlyDiscovery,
        FakeSourceEnrichment nafezlyEnrichment,
        FakeSourceDiscovery elharefaDiscovery,
        FakeSourceEnrichment elharefaEnrichment,
        List<ProjectSummary> searchResults,
        NotificationGrouper grouper,
        RecordingNotificationSender sender)
    {
        Db = db;
        Registry = registry;
        Settings = settings;
        Bus = bus;
        Enablement = enablement;
        GlobalStatus = globalStatus;
        Projects = projects;
        Owners = owners;
        Bidders = bidders;
        Snapshots = snapshots;
        SavedProjects = savedProjects;
        Saved = saved;
        Dispatcher = dispatcher;
        FeedStore = feedStore;
        Orchestrator = orchestrator;
        Bridge = bridge;
        MostaqlDiscovery = mostaqlDiscovery;
        MostaqlEnrichment = mostaqlEnrichment;
        NafezlyDiscovery = nafezlyDiscovery;
        NafezlyEnrichment = nafezlyEnrichment;
        ElharefaDiscovery = elharefaDiscovery;
        ElharefaEnrichment = elharefaEnrichment;
        SearchResults = searchResults;
        _grouper = grouper;
        _sender = sender;
    }

    public TestDatabase Db { get; }
    public SourceRegistry Registry { get; }
    public MemorySettingsRepository Settings { get; }
    public InProcessAuthorityBus Bus { get; }
    public PlatformEnablement Enablement { get; }
    public GlobalAppStatusService GlobalStatus { get; }
    public ProjectRepository Projects { get; }
    public OwnerRepository Owners { get; }
    public ProjectBidderRepository Bidders { get; }
    public ProfileSnapshotRepository Snapshots { get; }
    public SavedProjectRepository SavedProjects { get; }
    public SavedProjectsStore Saved { get; }
    public NotificationDispatcher Dispatcher { get; }
    public SourceFeedStore FeedStore { get; }
    public SourcePipelineOrchestrator Orchestrator { get; }
    public PipelineStoreBridge Bridge { get; }
    public FakeSourceDiscovery MostaqlDiscovery { get; }
    public FakeSourceEnrichment MostaqlEnrichment { get; }
    public FakeSourceDiscovery NafezlyDiscovery { get; }
    public FakeSourceEnrichment NafezlyEnrichment { get; }
    public FakeSourceDiscovery ElharefaDiscovery { get; }
    public FakeSourceEnrichment ElharefaEnrichment { get; }

    /// <summary>Scriptable result set behind the feed store's FTS search slot (RX-04).</summary>
    public List<ProjectSummary> SearchResults { get; }

    /// <summary>The real notification grouper the dispatcher feeds (E2E suite toggles its mode).</summary>
    public NotificationGrouper Grouper => _grouper;

    /// <summary>Every toast batch the dispatcher flushed, in arrival order (E2E suite asserts per-source buckets).</summary>
    public IReadOnlyList<IReadOnlyList<ProjectSummary>> SenderBatches => _sender.Batches.ToList();

    public static MobileReactiveHarness CreateStack(bool includeProfileRead = false)
    {
        var db = TestDatabase.Core();
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance, ElharefaSource.Instance]);
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;
        var elharefa = ElharefaSource.Instance.Id;

        var settings = new MemorySettingsRepository();
        // Unthrottled test pacing: production defaults (2-6 rpm + 1s safe spacing) would take
        // minutes to drain a 25-project burst; the RX suite asserts propagation, not pacing.
        settings.Set(mostaql, SettingsKeys.MaxRequestsPerMinute, 6000);
        settings.Set(nafezly, SettingsKeys.MaxRequestsPerMinute, 6000);
        settings.Set(elharefa, SettingsKeys.MaxRequestsPerMinute, 6000);
        settings.SetGlobal(SettingsKeys.SafeRequests, false);
        var bus = new InProcessAuthorityBus();
        var enablement = new PlatformEnablement(settings, registry, bus);
        var globalStatus = new GlobalAppStatusService(registry, marshal: static action => action());

        var projects = new ProjectRepository(db.Factory, registry);
        var owners = new OwnerRepository(db.Factory, registry);
        var bidders = new ProjectBidderRepository(db.Factory);
        var snapshots = new ProfileSnapshotRepository(db.Factory);
        var savedProjects = new SavedProjectRepository(db.Factory, registry);
        // Headless: no legacy Preferences payload exists off-device, so the importer stays null.
        var saved = new SavedProjectsStore(savedProjects);

        var sender = new RecordingNotificationSender();
        var grouper = new NotificationGrouper();
        var dispatcher = new NotificationDispatcher(
            sender, grouper, globalStatus, settings, enablement, bus, projects);

        var searchResults = new List<ProjectSummary>();
        // StubClock frozen at real-now: the store's 24h/today count windows read a deterministic
        // instant while rows stamped by repositories moments later still land inside the window.
        var clock = StubClock.Now();
        var feedStore = new SourceFeedStore(
            new RepositorySourceFeedDataProvider(
                projects,
                (source, query, limit, ct) => Task.FromResult(
                    Result<IReadOnlyList<ProjectSummary>>.Ok(searchResults.ToArray()))),
            registry.All.Select(static d => d.Id).ToArray(),
            marshal: static action => action(),
            clock: () => UtcTimestamp.Now(clock.Provider),
            notifications: dispatcher);

        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        var assetDownloads = new AssetDownloadService(
            new StubHttpPolicyFactory(),
            registry,
            new CookieJarProvider(registry.All),
            readiness);

        IReadOnlyList<ISourceProfileRead> profileReads = includeProfileRead
            ? [new StubProfileRead(mostaql)]
            : [];

        var pipelineFactory = new SourcePipelineFactory(
            projects,
            owners,
            bidders,
            assetDownloads,
            dispatcher,
            registry,
            settings,
            snapshots,
            profileReads,
            marshal: static action => action(),
            maintenance: null,
            featureFlags: null,
            authorityBus: bus);

        var mostaqlDiscovery = new FakeSourceDiscovery(mostaql);
        var nafezlyDiscovery = new FakeSourceDiscovery(nafezly);
        var elharefaDiscovery = new FakeSourceDiscovery(elharefa);
        var mostaqlEnrichment = new FakeSourceEnrichment(mostaql);
        var nafezlyEnrichment = new FakeSourceEnrichment(nafezly);
        var elharefaEnrichment = new FakeSourceEnrichment(elharefa);

        var orchestrator = new SourcePipelineOrchestrator(
            pipelineFactory,
            registry,
            globalStatus,
            settings,
            enablement,
            [mostaqlDiscovery, nafezlyDiscovery, elharefaDiscovery],
            [mostaqlEnrichment, nafezlyEnrichment, elharefaEnrichment],
            bus);

        var bridge = new PipelineStoreBridge(
            orchestrator, feedStore, registry, marshal: static action => action());

        var harness = new MobileReactiveHarness(
            db, registry, settings, bus, enablement, globalStatus,
            projects, owners, bidders, snapshots, savedProjects, saved, dispatcher,
            feedStore, orchestrator, bridge,
            mostaqlDiscovery, mostaqlEnrichment, nafezlyDiscovery, nafezlyEnrichment,
            elharefaDiscovery, elharefaEnrichment,
            searchResults, grouper, sender);
        harness.StartLoops();
        return harness;
    }

    private void StartLoops()
    {
        foreach (var pipeline in Orchestrator.All)
        {
            // Park the automatic cadence: paused poll loop (manual PollOnceAsync still works)
            // + 1h interval backstop, while the worker pool drains the queue live.
            pipeline.Poll.PollIntervalSeconds = PollIntervalSeconds.From(PlainInt.From(3600));
            pipeline.Poll.SetPaused(PlainBool.True);
            _ = Task.Run(() => pipeline.Poll.StartAsync(_loopCts.Token), _loopCts.Token);
            _ = Task.Run(() => pipeline.Pool.StartAsync(_loopCts.Token), _loopCts.Token);
        }
    }

    public void Dispose()
    {
        _loopCts.Cancel();
        Bridge.Dispose();
        Dispatcher.Dispose();
        _grouper.Dispose();
        Orchestrator.Dispose();
        _loopCts.Dispose();
        SqliteConnection.ClearAllPools();
        Db.Dispose();
    }

    /// <summary>Never-called HTTP policy: the fake enrichment path never downloads assets.</summary>
    private sealed class StubHttpPolicyFactory : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) => new();
    }

    /// <summary>Records every toast batch; always succeeds so HandleFlush completes synchronously.</summary>
    internal sealed class RecordingNotificationSender : INotificationSender
    {
        public ConcurrentQueue<IReadOnlyList<ProjectSummary>> Batches { get; } = new();

        public Task<Result<PlainBool>> SendAsync(
            IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
        {
            Batches.Enqueue(projects);
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }
    }

    /// <summary>Deterministic own-profile read for the RX-07 ProfileCrawlRunner path.</summary>
    private sealed class StubProfileRead(SourceId source) : ISourceProfileRead
    {
        public SourceId Source { get; } = source;

        public Task<ProfileReadResult?> ReadOwnProfileAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ProfileReadResult?>(new ProfileReadResult(
                PlainBool.True,
                new Dictionary<ProfileCanonKey, PlainString?>
                {
                    [ProfileCanonKey.From(PlainString.From("display_name"))] = PlainString.From("RX Harness"),
                },
                ErrorKind: null,
                HttpStatus: null,
                BodyBytes: null,
                PagesRead: PositiveInt.From(PlainInt.From(1))));
    }
}
