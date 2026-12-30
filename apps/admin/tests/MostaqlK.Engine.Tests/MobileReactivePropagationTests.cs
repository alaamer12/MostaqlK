using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Net.Http;
using System.Runtime.CompilerServices;
using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Collections;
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
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// RX-01..RX-14 — headless reactive-propagation suite (mobile-reactive-ui plan Phase R5,
/// Ring R3). Wires the REAL pipeline stack a phone runs — TestDatabase (SQLite v16),
/// SourcePipelineFactory + SourcePipelineOrchestrator, PollService, WorkerPool /
/// EnrichmentWorker, EnrichmentService, ProfileCrawlRunner, InProcessAuthorityBus,
/// PipelineStoreBridge, SourceFeedStore, NotificationDispatcher — with fakes ONLY at the
/// unmanaged ports (ISourceDiscovery, ISourceEnrichment, ISourceProfileRead,
/// IHttpClientPolicyFactory, INotificationSender, MemorySettingsRepository). Every assertion
/// proves a downstream surface updates with ZERO manual RefreshAsync calls.
/// The four Maui.Shared services under test are <c>&lt;Compile Include&gt;</c>-linked into this
/// project (headless-safe: injectable marshal, no MAUI surface).
/// </summary>
public sealed class MobileReactivePropagationTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(25);

    // ------------------------------------------------------------------
    // RX-01 — discovery without any feed tab open updates store + all 4 counts
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX01_PipelineDiscovery_WithoutProjectsTab_UpdatesFeedStoreAndAll4Counts()
    {
        using var h = MobileReactiveHarness.CreateStack();
        h.MostaqlDiscovery.ReturnSummaries(5);

        var snapshotCount = 0;
        h.FeedStore.SnapshotUpdated += _ => Interlocked.Increment(ref snapshotCount);

        // NOTE: no ProjectFeedViewModel is constructed anywhere — the bridge alone must drive
        // the store, exactly like a cold phone boot where the user never opens Projects.
        var pipeline = h.Orchestrator.For(SourceId.Mostaql);
        var poll = await pipeline.Poll.PollOnceAsync();
        Assert.True(poll.IsOk.Value, poll.IsOk.Value ? string.Empty : $"poll failed: {poll.Error}");

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(SourceId.Mostaql)?.Counts.Tracked.Value == 5,
            Generous, Tick);

        var snapshot = h.FeedStore.Peek(SourceId.Mostaql);
        Assert.NotNull(snapshot);
        Assert.Equal(5, snapshot.Counts.Tracked.Value);
        Assert.Equal(5, snapshot.Counts.Unread.Value);
        Assert.Equal(5, snapshot.Counts.Today.Value);
        Assert.Equal(5, snapshot.Counts.DiscoveredLast24h.Value);
        Assert.Equal(5, snapshot.Items.Count);
        Assert.True(snapshotCount > 0, "SnapshotUpdated never fired — the store is not reactive.");
    }

    // ------------------------------------------------------------------
    // RX-02 — 25-project enrichment burst coalesces into few snapshot applies
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX02_PipelineEnrichment_Burst25_CoalescesAndUpdatesInPlace()
    {
        using var h = MobileReactiveHarness.CreateStack();
        h.MostaqlDiscovery.ReturnSummaries(25);

        var snapshotCount = 0;
        h.FeedStore.SnapshotUpdated += _ => Interlocked.Increment(ref snapshotCount);

        // GlobalAppStatusService is the stream HomePage / MobileChromeViewModel bind to —
        // prove the same discovery burst reaches it without any feed-tab ViewModel alive.
        var statusDiscovered = 0;
        h.GlobalStatus.ProjectDiscovered += (_, _) => Interlocked.Increment(ref statusDiscovered);

        var pipeline = h.Orchestrator.For(SourceId.Mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () =>
            {
                var snap = h.FeedStore.Peek(SourceId.Mostaql);
                return snap is not null
                    && snap.Items.Count == 25
                    && snap.Items.All(i => i.Summary?.EnrichmentStatus == EnrichmentStatus.Enriched);
            },
            Generous, Tick);

        Assert.Equal(25, statusDiscovered);

        var final = h.FeedStore.Peek(SourceId.Mostaql);
        Assert.NotNull(final);
        Assert.Equal(25, final.Items.Count);
        Assert.All(final.Items, i =>
        {
            Assert.Equal(EnrichmentStatus.Enriched, i.Summary?.EnrichmentStatus);
            Assert.False(string.IsNullOrWhiteSpace(i.Summary?.Budget?.Primitive.Value));
        });

        // 60ms CoalesceWindow must collapse the 25 worker completions into far fewer applies.
        Assert.True(snapshotCount < 25,
            $"SnapshotUpdated fired {snapshotCount} times for 25 enrichments — coalescing broken.");
    }

    // ------------------------------------------------------------------
    // RX-03 — peer-source discovery updates its own snapshot, active source untouched
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX03_PeerSourceDiscovery_UpdatesBackgroundSnapshot_WithoutMorphing()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var nafezly = NafezlySource.Instance.Id;
        h.NafezlyDiscovery.ReturnSummaries(3);

        var pipeline = h.Orchestrator.For(nafezly);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(nafezly)?.Counts.Tracked.Value == 3,
            Generous, Tick);

        var peer = h.FeedStore.Peek(nafezly);
        Assert.NotNull(peer);
        Assert.Equal(3, peer.Counts.Tracked.Value);
        Assert.Equal(3, peer.Counts.Unread.Value);
        Assert.Equal(3, peer.Items.Count);

        // The active projection never morphed: mostaql stayed active and its feed untouched.
        Assert.Equal(SourceId.Mostaql, h.GlobalStatus.ActiveSource);
        Assert.Null(h.FeedStore.Peek(SourceId.Mostaql)?.Items.FirstOrDefault(i => i.Summary is not null));
    }

    // ------------------------------------------------------------------
    // RX-04 — background pipeline refresh never clobbers the active search slot
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX04_ActiveSearchSnapshot_NotClobberedByBackgroundPipelineRefresh()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var query = QueryString.From(PlainString.From("تصميم"));
        h.SearchResults.AddRange(
        [
            ProjectGenerator.Summary(SourceId.Mostaql),
            ProjectGenerator.Summary(SourceId.Mostaql),
        ]);

        await h.FeedStore.RefreshAsync(SourceId.Mostaql, query);
        await Polling.PollUntilAsync(
            () => h.FeedStore.PeekSearch(SourceId.Mostaql) is { Generation.Value: > 0 } s
                && s.Items.Count == 2,
            Generous, Tick);

        var searchBefore = h.FeedStore.PeekSearch(SourceId.Mostaql);
        Assert.NotNull(searchBefore);

        h.MostaqlDiscovery.ReturnSummaries(1);
        var pipeline = h.Orchestrator.For(SourceId.Mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(SourceId.Mostaql)?.Counts.Tracked.Value == 1,
            Generous, Tick);

        var recent = h.FeedStore.Peek(SourceId.Mostaql);
        Assert.NotNull(recent);
        Assert.Equal(1, recent.Counts.Tracked.Value);

        var searchAfter = h.FeedStore.PeekSearch(SourceId.Mostaql);
        Assert.NotNull(searchAfter);
        Assert.Equal(searchBefore.Generation, searchAfter.Generation);
        Assert.Equal(searchBefore.Items.Count, searchAfter.Items.Count);
        Assert.Equal(query.ToString(), searchAfter.Query?.ToString());
    }

    // ------------------------------------------------------------------
    // RX-05 — ProjectEnriched fires for rows outside the top-100 feed slice
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX05_ProjectEnriched_OlderThanTop100_NotifiesSubscribers()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var mostaql = SourceId.Mostaql;

        // Project #1: its enrichment is gated so it completes LAST, after 110 newer projects
        // have pushed it past the top-100 recent slice. It then fails terminally, so it stays
        // in the pending group — exactly the "old row outside the slice" case.
        var oldProject = ProjectGenerator.Summary(mostaql);
        var releaseOld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.MostaqlEnrichment.Handler = (key, _) =>
            key.ProjectId == oldProject.ProjectId
                ? GateThenFailAsync(releaseOld, key)
                : Task.FromResult(Result<ProjectDetails>.Ok(
                    EnrichmentDetailsGenerator.Enriched(key.Source, key.ProjectId)));

        var listing = new List<ProjectSummary> { oldProject };
        h.MostaqlDiscovery.Handler = _ =>
            Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok(listing.ToArray()));

        var enrichedIds = new ConcurrentDictionary<SourceProjectId, byte>();
        h.Bridge.ProjectEnriched += id => enrichedIds[id] = 0;

        var oldIdentity = new SourceProjectId(mostaql, oldProject.ProjectId);
        var pipeline = h.Orchestrator.For(mostaql);

        // Cycle 1: only the old project exists — it is discovered and its worker blocks on the gate.
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);
        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(mostaql)?.Items.Any(i => i.ProjectId == oldProject.ProjectId) == true,
            Generous, Tick);

        // The spec scenario bookmarks project #1 — SavedPage/ProjectDetailsPage subscribe to
        // SavedProjectsStore.Changed + Bridge.ProjectEnriched for exactly this row.
        var savedChanged = 0;
        h.Saved.Changed += () => Interlocked.Increment(ref savedChanged);
        Assert.True((await h.Saved.SetSavedAsync(oldIdentity, PlainBool.True)).Value);
        Assert.True(h.Saved.IsSaved(oldIdentity).Value);
        Assert.True(savedChanged > 0, "SavedProjectsStore.Changed never fired for the bookmark.");
        var savedRows = await h.SavedProjects.GetSavedSummariesAsync(mostaql);
        Assert.True(savedRows.IsOk.Value && savedRows.Value.Any(s => s.ProjectId == oldProject.ProjectId),
            "bookmarked row missing from saved_projects join");

        // Cycle 2: 110 newer projects arrive; they enrich instantly while #1 stays gated.
        listing.AddRange(Enumerable.Range(0, 110).Select(_ => ProjectGenerator.Summary(mostaql)));
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(mostaql)?.Items.Count >= 100
                && !h.FeedStore.Peek(mostaql)!.Items.Any(i => i.ProjectId == oldProject.ProjectId),
            Generous, Tick);

        // Now let #1 finish — terminally failed, still outside the slice.
        releaseOld.SetResult();
        await Polling.PollUntilAsync(() => enrichedIds.ContainsKey(oldIdentity), Generous, Tick);

        // The bridge event fired even though the row is beyond the top-100 slice, and the
        // bookmark survives untouched — SavedPage's reactive path keys off exactly this event.
        Assert.True(enrichedIds.ContainsKey(oldIdentity));
        Assert.True(h.Saved.IsSaved(oldIdentity).Value);
        var final = h.FeedStore.Peek(mostaql);
        Assert.NotNull(final);
        Assert.False(final.Items.Any(i => i.ProjectId == oldProject.ProjectId),
            "old project should still be outside the top-100 slice");
    }

    private static async Task<Result<ProjectDetails>> GateThenFailAsync(
        TaskCompletionSource gate, SourceProjectId key)
    {
        await gate.Task.ConfigureAwait(false);
        return Result<ProjectDetails>.Ok(
            EnrichmentDetailsGenerator.Failed("terminal parse failure", key.Source, key.ProjectId));
    }

    // ------------------------------------------------------------------
    // RX-06 — read flip propagates to feed counts AND notification history, zero pulls
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX06_MarkRead_PropagatesToFeedStore_AndNotificationDispatcher()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var mostaql = SourceId.Mostaql;
        var discovered = new ConcurrentQueue<SourceProjectId>();
        h.Bridge.ProjectDiscovered += id => discovered.Enqueue(id);

        h.MostaqlDiscovery.ReturnSummaries(1);
        var pipeline = h.Orchestrator.For(mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        SourceProjectId id = default;
        await Polling.PollUntilAsync(() => discovered.TryDequeue(out id), Generous, Tick);

        // Wait for the enrichment → notification path so history holds the row.
        await Polling.PollUntilAsync(
            () => h.Dispatcher.RecentHistory.Any(p => p.ProjectId == id.ProjectId),
            Generous, Tick);

        var historyItem = h.Dispatcher.RecentHistory.First(p => p.ProjectId == id.ProjectId);
        Assert.True(historyItem.IsUnread.Value, "history row should start unread");

        var historyChanged = 0;
        h.Dispatcher.HistoryChanged += () => Interlocked.Increment(ref historyChanged);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(mostaql)?.Counts.Unread.Value == 1,
            Generous, Tick);

        // The exact choke point every page calls on card tap — no refresh anywhere.
        h.FeedStore.ApplyOptimisticRead(mostaql, id.ProjectId);

        var snap = h.FeedStore.Peek(mostaql);
        Assert.NotNull(snap);
        Assert.Equal(0, snap.Counts.Unread.Value);
        Assert.False(snap.Items.First(i => i.ProjectId == id.ProjectId).IsUnread.Value);

        Assert.False(h.Dispatcher.RecentHistory.First(p => p.ProjectId == id.ProjectId).IsUnread.Value);
        Assert.True(historyChanged > 0, "HistoryChanged never fired for the read flip.");
    }

    // ------------------------------------------------------------------
    // RX-07 — authority bus signals propagate immediately to real subscribers
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX07_AuthorityBus_PollingEnablementAndProfileCrawl_PropagateImmediately()
    {
        using var h = MobileReactiveHarness.CreateStack(includeProfileRead: true);
        var nafezly = NafezlySource.Instance.Id;

        var pollingSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enablementSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var profileSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Bus.Subscribe<PollingStateChanged>(_ => pollingSeen.TrySetResult());
        h.Bus.Subscribe<SourceEnablementChanged>(e =>
        {
            if (e.Signal.Source == nafezly)
            {
                enablementSeen.TrySetResult();
            }
        });
        h.Bus.Subscribe<ProfileSnapshotRecorded>(e =>
        {
            if (e.Signal.Source == SourceId.Mostaql)
            {
                profileSeen.TrySetResult();
            }
        });

        h.Bus.Publish(new PollingStateChanged(PlainBool.False));
        h.Bus.Publish(new SourceEnablementChanged(nafezly, PlainBool.False));

        // The orchestrator's real subscription must apply the disable to the live pipeline.
        var nafezlyPipeline = h.Orchestrator.For(nafezly);
        await Polling.PollUntilAsync(
            () => !nafezlyPipeline.Poll.PlatformEnabled.Value,
            Generous, Tick);

        // Real ProfileCrawlRunner path: forced sync → read → snapshot row → bus signal.
        var mostaqlPipeline = h.Orchestrator.For(SourceId.Mostaql);
        var sync = await mostaqlPipeline.Poll.SyncProfileNowAsync();
        Assert.True(sync.IsOk.Value, sync.IsOk.Value ? string.Empty : $"profile sync failed: {sync.Error}");

        await Task.WhenAll(
            pollingSeen.Task.WaitAsync(Generous),
            enablementSeen.Task.WaitAsync(Generous),
            profileSeen.Task.WaitAsync(Generous));
    }

    // ------------------------------------------------------------------
    // RX-08 — subscribe/unsubscribe lifecycle leaves zero stale callbacks
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX08_SubscriptionLifecycle_NoLeaksAfterUnsubscribe()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var mostaql = SourceId.Mostaql;

        var discoveredCalls = 0;
        var enrichedCalls = 0;
        var snapshotCalls = 0;

        void OnDiscovered(SourceProjectId id) => Interlocked.Increment(ref discoveredCalls);
        void OnEnriched(SourceProjectId id) => Interlocked.Increment(ref enrichedCalls);
        void OnSnapshot(FeedSnapshot snap) => Interlocked.Increment(ref snapshotCalls);

        // Permanent control subscribers prove the streams are still live. With the identity
        // marshal every raise is synchronous, so once the controls observe the final events a
        // detached handler cannot fire afterwards — no timed soak required.
        var liveDiscovered = 0;
        var liveEnriched = 0;
        var liveSnapshots = 0;
        h.Bridge.ProjectDiscovered += _ => Interlocked.Increment(ref liveDiscovered);
        h.Bridge.ProjectEnriched += _ => Interlocked.Increment(ref liveEnriched);
        h.FeedStore.SnapshotUpdated += _ => Interlocked.Increment(ref liveSnapshots);

        // 10 open/close cycles: subscribe then detach, exactly like OnAppearing/OnDisappearing.
        for (var i = 0; i < 10; i++)
        {
            h.Bridge.ProjectDiscovered += OnDiscovered;
            h.Bridge.ProjectEnriched += OnEnriched;
            h.FeedStore.SnapshotUpdated += OnSnapshot;
            h.Bridge.ProjectDiscovered -= OnDiscovered;
            h.Bridge.ProjectEnriched -= OnEnriched;
            h.FeedStore.SnapshotUpdated -= OnSnapshot;
        }

        h.MostaqlDiscovery.ReturnSummaries(2);
        var pipeline = h.Orchestrator.For(mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () =>
            {
                var snap = h.FeedStore.Peek(mostaql);
                return snap is not null
                    && snap.Items.Count == 2
                    && snap.Items.All(i => i.Summary?.EnrichmentStatus == EnrichmentStatus.Enriched);
            },
            Generous, Tick);

        // Deterministic barrier: wait until the live controls have seen every event the burst
        // produced, then assert the detached spies stayed silent.
        await Polling.PollUntilAsync(
            () => liveDiscovered >= 2 && liveEnriched >= 2 && liveSnapshots > 0,
            Generous, Tick);
        Assert.Equal(0, discoveredCalls);
        Assert.Equal(0, enrichedCalls);
        Assert.Equal(0, snapshotCalls);
    }

    // ------------------------------------------------------------------
    // RX-09 — keyed diff emits only granular deltas, never Reset (scroll anchor safe)
    // ------------------------------------------------------------------
    [Fact]
    public void RX09_KeyedFilterDiff_InPlaceChanges_ProduceMinimalDeltaZeroReset()
    {
        // Mirrors the ProjectsPage local-filter projection: UnreadOnly + MinBudget=100 +
        // Sort=BudgetDesc — the exact predicate/order ApplyLocalFilters feeds KeyedCollectionSync.
        var rows = new[]
        {
            new FilterRow("a", isUnread: true, budget: 100m),
            new FilterRow("b", isUnread: true, budget: 200m),
            new FilterRow("c", isUnread: true, budget: 50m),
        };
        var target = new ObservableCollection<FilterRow>();
        var actions = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, e) => actions.Add(e.Action);

        List<FilterRow> Desired() =>
            rows.Where(r => r.IsUnread && r.Budget >= 100m)
                .OrderByDescending(r => r.Budget)
                .ToList();

        void AssertGranularOnly()
        {
            Assert.All(actions, a => Assert.True(a is NotifyCollectionChangedAction.Add
                or NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Move));
            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
        }

        // Initial paint: "c" sits below MinBudget → only a,b enter, BudgetDesc order.
        KeyedCollectionSync.Sync(target, Desired());
        Assert.Equal(new[] { rows[1], rows[0] }, target);
        AssertGranularOnly();

        // In-place enrichment: "c" gains $250 → crosses MinBudget AND tops the sort → one Add.
        actions.Clear();
        rows[2].Budget = 250m;
        KeyedCollectionSync.Sync(target, Desired());
        Assert.Equal(new[] { rows[2], rows[1], rows[0] }, target);
        Assert.Contains(NotifyCollectionChangedAction.Add, actions);
        AssertGranularOnly();

        // In-place re-rank: "a" jumps to $500 → BudgetDesc moves it to the front.
        actions.Clear();
        rows[0].Budget = 500m;
        KeyedCollectionSync.Sync(target, Desired());
        Assert.Equal(new[] { rows[0], rows[2], rows[1] }, target);
        Assert.Contains(NotifyCollectionChangedAction.Move, actions);
        AssertGranularOnly();

        // In-place read flip: "b" leaves the UnreadOnly projection → exactly one Remove.
        actions.Clear();
        rows[1].IsUnread = false;
        KeyedCollectionSync.Sync(target, Desired());
        Assert.Equal(new[] { rows[0], rows[2] }, target);
        Assert.Contains(NotifyCollectionChangedAction.Remove, actions);
        AssertGranularOnly();

        // Every surviving instance is the SAME object — scroll anchors survive.
        Assert.Same(rows[0], target[0]);
        Assert.Same(rows[2], target[1]);
    }

    private sealed class FilterRow(string key, bool isUnread, decimal budget)
    {
        public string Key { get; } = key;
        public bool IsUnread { get; set; } = isUnread;
        public decimal Budget { get; set; } = budget;

        public override bool Equals(object? obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
    }

    // ------------------------------------------------------------------
    // RX-10 — cold boot WarmAllSources paints existing DB rows with zero pulls
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX10_ColdBootWarmAllSources_PopulatesExistingDbRowsImmediately()
    {
        using var h = MobileReactiveHarness.CreateStack();

        // Pre-populate SQLite directly: 12 mostaql + 4 nafezly rows already committed.
        foreach (var summary in Enumerable.Range(0, 12).Select(_ => ProjectGenerator.Summary(SourceId.Mostaql)))
        {
            Assert.True((await h.Projects.InsertSummaryAsync(summary)).IsOk.Value);
        }

        var nafezly = NafezlySource.Instance.Id;
        foreach (var summary in Enumerable.Range(0, 4).Select(_ => ProjectGenerator.Summary(nafezly)))
        {
            Assert.True((await h.Projects.InsertSummaryAsync(summary)).IsOk.Value);
        }

        // No poll ran, no manual refresh — WarmAllSources is the only trigger (frame-0 boot path).
        h.Bridge.WarmAllSources();

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(SourceId.Mostaql)?.Counts.Tracked.Value == 12
                && h.FeedStore.Peek(nafezly)?.Counts.Tracked.Value == 4,
            Generous, Tick);

        var mostaql = h.FeedStore.Peek(SourceId.Mostaql);
        var peer = h.FeedStore.Peek(nafezly);
        Assert.NotNull(mostaql);
        Assert.NotNull(peer);
        Assert.Equal(12, mostaql.Counts.Tracked.Value);
        Assert.Equal(12, mostaql.Items.Count);
        Assert.Equal(4, peer.Counts.Tracked.Value);
        Assert.Equal(4, peer.Items.Count);
    }

    // ------------------------------------------------------------------
    // RX-11 — terminal enrichment failure propagates status + event automatically
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX11_BackgroundWorkerFailure_PropagatesFailedStatusToFeedStoreAndEvent()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var mostaql = SourceId.Mostaql;

        h.MostaqlEnrichment.Handler = (key, _) => Task.FromResult(Result<ProjectDetails>.Ok(
            EnrichmentDetailsGenerator.Failed("terminal parse failure", key.Source, key.ProjectId)));

        var discovered = new ConcurrentQueue<SourceProjectId>();
        var enriched = new ConcurrentQueue<SourceProjectId>();
        h.Bridge.ProjectDiscovered += id => discovered.Enqueue(id);
        h.Bridge.ProjectEnriched += id => enriched.Enqueue(id);

        h.MostaqlDiscovery.ReturnSummaries(1);
        var pipeline = h.Orchestrator.For(mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        SourceProjectId id = default;
        await Polling.PollUntilAsync(() => discovered.TryDequeue(out id), Generous, Tick);

        await Polling.PollUntilAsync(
            () => enriched.TryPeek(out var e) && e == id,
            Generous, Tick);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(mostaql)?.Items.Any(
                i => i.ProjectId == id.ProjectId
                    && i.Summary?.EnrichmentStatus == EnrichmentStatus.Failed) == true,
            Generous, Tick);
    }

    // ------------------------------------------------------------------
    // RX-12 — EnforcePerSourceCap keeps the NEWEST 25 rows per source
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX12_EnforcePerSourceCap_KeepsNewest25PerSource()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var mostaql = SourceId.Mostaql;
        var elharefa = ElharefaSource.Instance.Id;

        var olderBatch = Enumerable.Range(0, 15).Select(_ => ProjectGenerator.Summary(mostaql)).ToList();
        var newestBatch = Enumerable.Range(0, 20).Select(_ => ProjectGenerator.Summary(mostaql)).ToList();
        var peerBatch = Enumerable.Range(0, 3).Select(_ => ProjectGenerator.Summary(elharefa)).ToList();

        Assert.True((await h.Dispatcher.NotifyNewProjectsAsync(olderBatch)).IsOk.Value);
        Assert.True((await h.Dispatcher.NotifyNewProjectsAsync(peerBatch)).IsOk.Value);
        Assert.True((await h.Dispatcher.NotifyNewProjectsAsync(newestBatch)).IsOk.Value);

        var retainedMostaql = h.Dispatcher.RecentHistory.Where(p => p.Source == mostaql).ToList();
        var retainedPeer = h.Dispatcher.RecentHistory.Where(p => p.Source == elharefa).ToList();

        Assert.Equal(25, retainedMostaql.Count);
        Assert.Equal(3, retainedPeer.Count);

        var retainedIds = retainedMostaql.Select(p => p.ProjectId).ToHashSet();
        Assert.All(newestBatch, expected => Assert.Contains(expected.ProjectId, retainedIds));
    }

    // ------------------------------------------------------------------
    // RX-13 — Elharefa peer discovery updates its own snapshot cleanly
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX13_ElharefaPeerDiscovery_UpdatesSnapshotWithoutMorphing()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var elharefa = ElharefaSource.Instance.Id;
        h.ElharefaDiscovery.ReturnSummaries(4);

        var pipeline = h.Orchestrator.For(elharefa);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        await Polling.PollUntilAsync(
            () => h.FeedStore.Peek(elharefa)?.Counts.Tracked.Value == 4,
            Generous, Tick);

        var snap = h.FeedStore.Peek(elharefa);
        Assert.NotNull(snap);
        Assert.Equal(4, snap.Counts.Tracked.Value);
        Assert.Equal(4, snap.Items.Count);
        Assert.Equal(SourceId.Mostaql, h.GlobalStatus.ActiveSource);
    }

    // ------------------------------------------------------------------
    // RX-14 — UpdateProjectSummaries batches changes and skips no-op updates
    // ------------------------------------------------------------------
    [Fact]
    public async Task RX14_UpdateProjectSummaries_BatchesAndSkipsNoOp()
    {
        using var h = MobileReactiveHarness.CreateStack();
        var item = ProjectGenerator.Summary(SourceId.Mostaql);
        Assert.True((await h.Dispatcher.NotifyNewProjectsAsync([item])).IsOk.Value);

        var raises = 0;
        h.Dispatcher.HistoryChanged += () => Interlocked.Increment(ref raises);

        // Identical summary -> zero HistoryChanged notifications.
        h.Dispatcher.UpdateProjectSummaries([item]);
        Assert.Equal(0, raises);

        // Delta summary -> exactly one HistoryChanged notification for the batch.
        var enriched = new ProjectSummary
        {
            Source = item.Source,
            ProjectId = item.ProjectId,
            Title = item.Title,
            Url = item.Url,
            Description = PlainString.From("Updated description"),
            ClientName = item.ClientName,
            ClientMeta = item.ClientMeta,
            PublishTimeNumber = item.PublishTimeNumber,
            PublishTimeText = item.PublishTimeText,
            ProposalCount = item.ProposalCount,
            ProposalCountText = item.ProposalCountText,
            Budget = item.Budget,
            DeliveryDays = item.DeliveryDays,
            SkillsText = item.SkillsText,
            ProjectStatus = item.ProjectStatus,
            IsUnread = item.IsUnread,
            EnrichmentStatus = EnrichmentStatus.Enriched,
            DiscoveredAt = item.DiscoveredAt,
            EnrichedAt = UtcTimestamp.Now(),
        };
        h.Dispatcher.UpdateProjectSummaries([enriched, item]);
        Assert.Equal(1, raises);
    }
}
