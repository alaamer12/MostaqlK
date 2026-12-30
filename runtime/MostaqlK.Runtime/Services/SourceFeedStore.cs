using System.Collections.Concurrent;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// The lifecycle state of one feed row. The owner doctrine: <b>a UI item ALWAYS exists</b> —
/// it changes state, it is never blocked on a query and never missing.
/// <list type="bullet">
/// <item><description><see cref="Provisional"/> — skeleton/optimistic row painted from memory the same frame the source is opened.</description></item>
/// <item><description><see cref="Confirmed"/> — row backed by a real <see cref="ProjectSummary"/> from the store.</description></item>
/// <item><description><see cref="Stale"/> — confirmed data shown dimmed while a refine pass is in flight (stale-while-revalidate).</description></item>
/// <item><description><see cref="Broken"/> — the query failed: an honest placeholder carrying its message; retry re-enqueues the source refresh.</description></item>
/// </list>
/// </summary>
public enum FeedRowState
{
    Provisional,
    Confirmed,
    Stale,
    Broken,
}

/// <summary>
/// How usable a peeked snapshot is <i>right now</i>: <see cref="Cold"/> = provisional-only
/// (nothing confirmed has ever landed for this query), <see cref="Fresh"/> = recently stamped,
/// <see cref="Stale"/> = still shown, but past the freshness horizon and awaiting refine.
/// </summary>
public enum SnapshotFreshness
{
    Cold,
    Fresh,
    Stale,
}

/// <summary>Whole-store totals carried alongside a snapshot so the footer never queries the DB either.</summary>
public sealed record CountsSnapshot(NonNegativeInt Tracked, NonNegativeInt Unread, NonNegativeInt Today, NonNegativeInt DiscoveredLast24h)
{
    public static CountsSnapshot Zero { get; } = new(NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeInt.Zero);
}

/// <summary>
/// One feed row in the read model. <see cref="Summary"/> is present for the
/// <see cref="FeedRowState.Confirmed"/>/<see cref="FeedRowState.Stale"/> states; the others are
/// honest shells (never a hole in the list).
/// </summary>
public sealed record FeedItem
{
    public required SourceId Source { get; init; }
    public SiteProjectId? ProjectId { get; init; }
    public required FeedRowState State { get; init; }

    /// <summary>The row's data once confirmed (dimmed while <see cref="FeedRowState.Stale"/>).</summary>
    public ProjectSummary? Summary { get; init; }

    /// <summary>Honest failure copy shown by a <see cref="FeedRowState.Broken"/> placeholder.</summary>
    public DiagnosticMessage? ErrorMessage { get; init; }

    public PlainBool IsUnread => Summary?.IsUnread ?? PlainBool.False;

    /// <summary>Skeleton row with no project identity.</summary>
    public static FeedItem Provisional(SourceId source) =>
        new() { Source = source, ProjectId = null, State = FeedRowState.Provisional };

    public static FeedItem ConfirmedProject(ProjectSummary summary) =>
        new() { Source = summary.Source, ProjectId = summary.ProjectId, State = FeedRowState.Confirmed, Summary = summary };

    public static FeedItem StaleProject(ProjectSummary summary) =>
        new() { Source = summary.Source, ProjectId = summary.ProjectId, State = FeedRowState.Stale, Summary = summary };

    public static FeedItem Broken(SourceId source, DiagnosticMessage message) =>
        new() { Source = source, ProjectId = null, State = FeedRowState.Broken, ErrorMessage = message };
}

/// <summary>
/// An IMMUTABLE per-source feed state: the only thing the UI reads. Writers (the store's ingest
/// passes) build the next snapshot completely and then swap a single pointer — readers never
/// lock, never await, never touch the database. <see cref="Generation"/> is the per-source
/// monotonic batch counter: an apply whose generation is older than the current one is dropped.
/// </summary>
public sealed record FeedSnapshot
{
    public required SourceId Source { get; init; }
    public required IReadOnlyList<FeedItem> Items { get; init; }
    public required CountsSnapshot Counts { get; init; }

    /// <summary>Monotonic per-source batch counter; 0 = provisional shell, ≥1 = a real apply.</summary>
    public required NonNegativeLong Generation { get; init; }

    /// <summary>UTC stamp of the apply that produced this snapshot.</summary>
    public required UtcTimestamp StampedAt { get; init; }

    public required SnapshotFreshness Freshness { get; init; }

    /// <summary>The active search term this snapshot answers (null = the recent list).</summary>
    public QueryString? Query { get; init; }

    /// <summary>Pass-level failure copy (query failed ⇒ the snapshot is a Broken page with retry, never a blank list).</summary>
    public DiagnosticMessage? Error { get; init; }

    public PlainBool IsProvisional => PlainBool.From(Generation.Value == 0 && Error is null);

    /// <summary>Peek-time freshness reclassification — pure arithmetic on the stamp, never a query.</summary>
    public FeedSnapshot ReclassifiedAt(UtcTimestamp now, TimeSpan staleAfter)
    {
        if (Freshness == SnapshotFreshness.Cold)
        {
            return this;
        }

        var want = now.Primitive.Value - StampedAt.Primitive.Value > staleAfter ? SnapshotFreshness.Stale : SnapshotFreshness.Fresh;
        return want == Freshness ? this : this with { Freshness = want };
    }
}

/// <summary>
/// The bounded data seam the store runs OFF the click path. The app wires this to the EXISTING
/// repository queries (the old <c>ProjectFeedViewModel.LoadAsync</c> shape: recent page, FTS
/// search page, tracked/unread totals, added-today count); tests wire a fake. Every method takes
/// the pass cancellation token so a superseded batch stops its queries. The list methods carry a
/// hard <see cref="SourceFeedStore.RecentPageLimit"/>/<see cref="SourceFeedStore.SearchPageLimit"/>
/// — the LIMIT audit of the v3 plan, step 1.
/// </summary>
public interface ISourceFeedDataProvider
{
    public Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentAsync(SourceId source, PositiveInt limit, CancellationToken cancellationToken);

    public Task<Result<IReadOnlyList<ProjectSummary>>> SearchAsync(SourceId source, QueryString query, PositiveInt limit, CancellationToken cancellationToken);

    public Task<Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>> CountTrackedAsync(SourceId source, CancellationToken cancellationToken);

    public Task<Result<NonNegativeInt>> CountAddedTodayAsync(SourceId source, CancellationToken cancellationToken);

    /// <summary>Projects discovered at or after <paramref name="sinceUtc"/> — backs the atomic 24h discovery-rate KPI.</summary>
    public Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source, UtcTimestamp sinceUtc, CancellationToken cancellationToken);
}

/// <summary>
/// Application-side <see cref="ISourceFeedDataProvider"/> over the real repositories. The FTS
/// implementation arrives as a delegate (not the concrete <c>FtsQueryService</c>) so the store and
/// this adapter stay free of the Dapper/Sqlite stack and remain linkable into the headless
/// ParserTests harness.
/// </summary>
public sealed class RepositorySourceFeedDataProvider : ISourceFeedDataProvider
{
    private readonly IProjectRepository _projects;
    private readonly Func<SourceId, QueryString, PositiveInt, CancellationToken, Task<Result<IReadOnlyList<ProjectSummary>>>> _search;

    public RepositorySourceFeedDataProvider(
        IProjectRepository projects,
        Func<SourceId, QueryString, PositiveInt, CancellationToken, Task<Result<IReadOnlyList<ProjectSummary>>>> search)
    {
        _projects = projects;
        _search = search;
    }

    public Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentAsync(SourceId source, PositiveInt limit, CancellationToken cancellationToken) =>
        _projects.GetRecentAsync(source, limit, cancellationToken);

    public Task<Result<IReadOnlyList<ProjectSummary>>> SearchAsync(SourceId source, QueryString query, PositiveInt limit, CancellationToken cancellationToken) =>
        _search(source, query, limit, cancellationToken);

    public Task<Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>> CountTrackedAsync(SourceId source, CancellationToken cancellationToken) =>
        _projects.CountTrackedAsync(source, cancellationToken);

    public Task<Result<NonNegativeInt>> CountAddedTodayAsync(SourceId source, CancellationToken cancellationToken) =>
        _projects.CountAddedTodayAsync(source, cancellationToken);

    public Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source, UtcTimestamp sinceUtc, CancellationToken cancellationToken) =>
        _projects.CountDiscoveredSinceAsync(source, sinceUtc, cancellationToken);
}

/// <summary>
/// The frame-decoupled read model (v3 plan Step 1): <b>the render loop never queries the DB, it
/// only reads memory; the DB feeds memory.</b> Local SQLite is treated as just another slow async
/// source with tail latency — a 0.5 ms query that occasionally takes 80 ms must still never drop
/// a frame. Consumers call <see cref="Peek"/> (O(1), synchronous, never awaits) to paint and
/// subscribe to <see cref="SnapshotUpdated"/> (raised on the dispatcher) for refine batches; the
/// store itself runs the existing bounded repository queries off the click path, coalesces bursts
/// through a <see cref="CoalesceWindow"/> quiet period into ONE batched apply, build-next-then-
/// pointer-swaps the per-source snapshot (no reader locks), and cancels superseded generations so
/// a stale query can never paint over a newer one.
/// <para>
/// Rows exist in every state (<see cref="FeedRowState"/>): a cold source paints Provisional
/// skeletons the instant it is requested, a failed query produces a Broken snapshot with retry
/// copy — never a blank list and never a blocked UI. After an interactive apply lands, the other
/// registered sources are prefetched in the background at lowest priority (warm-peer), so the
/// next morph is memory-hot; those prefetches are cancelled on supersession.
/// </para>
/// <para>
/// <b>Concurrency model:</b> per-source state sits behind its own <c>Gate</c> lock (writers only;
/// the lock is never taken by <see cref="Peek"/>); snapshots are immutable records swapped through
/// a <see langword="volatile"/> field reference, so a reader sees either the whole old snapshot or
/// the whole new one — the double-buffered read model, no lock on the read side.
/// </para>
/// </summary>
public sealed class SourceFeedStore
{
    /// <summary>Hard bound on the recent page the store asks the provider for (same 100 the feed always used).</summary>
    public static PositiveInt RecentPageLimit { get; } = PositiveInt.From(PlainInt.From(100));

    /// <summary>Hard bound on the FTS page (the raw <c>MATCH</c> result set was unbounded before this wave).</summary>
    public static PositiveInt SearchPageLimit { get; } = PositiveInt.From(PlainInt.From(50));

    /// <summary>Burst window: refresh requests arriving within this quiet period collapse into ONE query pass / apply.</summary>
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(60);

    /// <summary>A snapshot older than this reads as <see cref="SnapshotFreshness.Stale"/> from <see cref="Peek"/> (dimmed, awaiting refine) instead of <see cref="SnapshotFreshness.Fresh"/>.</summary>
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromSeconds(90);

    /// <summary>Warm-peer prefetch skips a peer whose snapshot is younger than this (memory is already hot enough).</summary>
    public static readonly TimeSpan PeerPrefetchTtl = TimeSpan.FromSeconds(30);

    /// <summary>Number of Provisional skeleton rows a cold shell paints (roughly a viewport of cards).</summary>
    public static PositiveInt ProvisionalSkeletonRows { get; } = PositiveInt.From(PlainInt.From(5));

    private readonly ISourceFeedDataProvider _data;
    private readonly IReadOnlyList<SourceId> _sources;
    private readonly Action<Action> _marshal;
    private readonly Func<UtcTimestamp> _clock;
    private readonly TimeSpan _staleAfter;
    private readonly Action<PlainString, Exception?>? _faultSink;
    private readonly INotificationDispatcher? _notifications;

    /// <summary>
    /// FEED BUG HUNT (2026-11-01, dev74): optional diagnostics sink for the <c>FeedDiag.*</c>
    /// checkpoints. Null in headless hosts (ParserTests builds this file too and must stay silent);
    /// the app wires it to <c>InteractionLogger.Mark</c>. Remove with the hunt.
    /// </summary>
    private readonly Action<PlainString, PlainString, object?>? _diag;

    /// <summary>
    /// Per-source state is keyed by (source, slot): the <b>recent</b> slot (<c>IsSearch == false</c>)
    /// always answers the home/badge/switcher reads, while the <b>search</b> slot
    /// (<c>IsSearch == true</c>) holds the active FTS page. Splitting them means a ProjectsPage
    /// search can never clobber — or be clobbered by — the background pipeline refresh that feeds
    /// every other surface (reactive-UI plan Break #7).
    /// </summary>
    private readonly record struct FeedKey(SourceId Source, bool IsSearch);

    private readonly ConcurrentDictionary<FeedKey, SourceState> _states = new();
    private readonly Lock _prefetchGate = new();
    private CancellationTokenSource? _prefetchCts;

    /// <summary>
    /// Raised once per applied snapshot batch, marshalled onto the UI dispatcher. THE single feed
    /// trigger for renderers (kills the old double-trigger: nothing else repaints the list).
    /// </summary>
    public event Action<FeedSnapshot>? SnapshotUpdated;

    public SourceFeedStore(
        ISourceFeedDataProvider data,
        IReadOnlyList<SourceId> sources,
        Action<Action>? marshal = null,
        Func<UtcTimestamp>? clock = null,
        TimeSpan? staleAfter = null,
        Action<PlainString, Exception?>? faultSink = null,
        Action<PlainString, PlainString, object?>? diag = null,
        INotificationDispatcher? notifications = null)
    {
        _data = data;
        _sources = sources;
        // Default marshal is identity (headless/test hosts); the app passes the dispatcher post.
        _marshal = marshal ??= action => action();
        _clock = clock ??= () => UtcTimestamp.Now();
        _staleAfter = staleAfter ?? DefaultStaleAfter;
        _faultSink = faultSink;
        _diag = diag;
        _notifications = notifications;
    }

    /// <summary>FEED BUG HUNT (dev74): one checkpoint line, no-op when the host wired no sink.</summary>
    [ErrorOutcome(ErrorOutcome.Ignored, Label = "SourceFeedStore.Diag")]
    private void Diag(string checkpoint, string variant, object? data)
    {
        try
        {
            _diag?.Invoke(PlainString.From(checkpoint), PlainString.From(variant), data);
        }
        catch
        {
            // Diagnostics never take down the read model they are observing.
        }
    }

    /// <summary>The registered source ids (for hosts that must not resolve <c>SourceRegistry</c> themselves).</summary>
    public IReadOnlyList<SourceId> Sources => _sources;

    // -----------------------------------------------------------------
    // Reader surface — O(1) memory, NEVER awaits, NEVER queries
    // -----------------------------------------------------------------

    /// <summary>
    /// The snapshot the UI paints from: a volatile pointer read of the per-source immutable
    /// snapshot plus a pure stamp comparison for freshness. Never blocks: cold memory returns the
    /// Provisional shell (or null before the first request — the renderer then paints its own
    /// skeleton, it never blanks or spins).
    /// </summary>
    public FeedSnapshot? Peek(SourceId source) => PeekSlot(source, isSearch: false);

    /// <summary>The active FTS search snapshot for a source (null until a search refresh lands).</summary>
    public FeedSnapshot? PeekSearch(SourceId source) => PeekSlot(source, isSearch: true);

    private FeedSnapshot? PeekSlot(SourceId source, bool isSearch)
    {
        if (!_states.TryGetValue(new FeedKey(source, isSearch), out var state))
        {
            return null;
        }

        var snapshot = state.Snapshot;
        return snapshot?.ReclassifiedAt(_clock(), _staleAfter);
    }

    /// <summary>The generation currently authoritative for a source's recent slot (0 before any pass applied).</summary>
    public NonNegativeLong CurrentGeneration(SourceId source) =>
        _states.TryGetValue(new FeedKey(source, IsSearch: false), out var state)
            ? state.Generation
            : NonNegativeLong.Zero;

    // -----------------------------------------------------------------
    // Writer surface — off the click path, coalesced, generation-guarded
    // -----------------------------------------------------------------

    /// <summary>
    /// Requests a refresh of one source (optionally scoped to a search term). Bursts within the
    /// <see cref="CoalesceWindow"/> quiet period collapse into ONE query pass and ONE apply. A
    /// user-intent call supersedes any in-flight pass of the source (its results are then dropped
    /// even if the provider ignores cancellation) and cancels the outstanding warm-peer prefetch.
    /// Returns the task that finishes when the batch loop goes quiet again.
    /// </summary>
    public Task RefreshAsync(SourceId source, QueryString? query = null, CancellationToken cancellationToken = default) =>
        RefreshCoreAsync(source, query, cancellationToken, background: false);

    /// <summary>
    /// Machine-driven refresh (pipeline discovery/enrichment events routed through
    /// <c>PipelineStoreBridge</c>): identical coalescing to <see cref="RefreshAsync"/>, but the
    /// request NEVER counts as user intent — it does not supersede an in-flight pass and does not
    /// chain a warm-peer prefetch. A burst of worker completions therefore collapses into the
    /// next quiet-window pass instead of stampeding generation cancellations (reactive plan RX-02).
    /// </summary>
    public Task RefreshFromPipelineAsync(SourceId source) =>
        RefreshCoreAsync(source, query: null, CancellationToken.None, background: true);

    /// <summary>Internal form: <paramref name="background"/> marks warm-peer prefetch (never cancels the interactive chain, never chains another prefetch).</summary>
    private Task RefreshCoreAsync(SourceId source, QueryString? query, CancellationToken cancellationToken, bool background)
    {
        var isSearch = query is not null;
        Diag("FeedDiag.Request", background ? "BG" : "UI", new
        {
            source = source.ToString(),
            query = query?.ToString(),
            gen = CurrentGeneration(source).Value,
            snapItems = PeekSlot(source, isSearch)?.Items.Count ?? -1,
            loopRunning = StateFor(source, isSearch).BatchLoop is { IsCompleted: false },
        });

        var state = StateFor(source, isSearch);
        lock (state.Gate)
        {
            state.RequestedQuery = query;
            state.CallerToken = cancellationToken;
            state.BatchRequested = PlainBool.True;
            if (!background)
            {
                state.UserRequested = PlainBool.True;

                // Supersession of an in-flight pass: kill its token now so the running queries
                // stop early; the batch loop (already awake through BatchRequested) starts the
                // newest pass with a fresh generation. A pass still completing after the cancel
                // is harmless — its generation check drops every result.
                if (state.RunCts is { } inflight)
                {
#pragma warning disable S6966, VSTHRD103 // RefreshAsync must hand every burst caller the IDENTICAL shared batch task; awaiting CancelAsync here would wrap it per-caller.
                    inflight.Cancel();
#pragma warning restore S6966, VSTHRD103
                    state.RunCts = null;
                }
            }

            // Cold paint: with NO snapshot at all, publish the Provisional shell synchronously so
            // the caller's very next frame renders shimmer rows instead of waiting the coalesce
            // window. (UI items always exist — this is the read side of that promise.)
            if (state.Snapshot is null)
            {
                PublishLocked(state, BuildProvisionalShell(source, query));
            }
        }

        if (!background)
        {
            // The newest interactive intent outranks every outstanding peer prefetch: cancel them.
            lock (_prefetchGate)
            {
                try
                {
#pragma warning disable S6966, VSTHRD103 // Same task-identity constraint as the RunCts cancel above.
                    _prefetchCts?.Cancel();
#pragma warning restore S6966, VSTHRD103
                }
                catch (ObjectDisposedException)
                {
                    // The chain finished (and cleaned itself) concurrently — nothing to cancel.
                }

                _prefetchCts = null;
            }
        }

        lock (state.Gate)
        {
            // A batch loop is already running for this source; it will serve the new request.
            if (state.BatchLoop is { IsCompleted: false } running)
            {
                return running;
            }

            var loop = RunBatchLoopAsync(state, source);
            state.BatchLoop = loop;
            return loop;
        }
    }

    /// <summary>
    /// Optimistic local flip (card tap): the row exists NOW as read, the DB truth arrives via the
    /// deferred write; the overlay set keeps a refine pass racing that write from resurrecting the
    /// unread flag (no flicker). Re-publishes the snapshot under the SAME generation (an overlay,
    /// not a new batch), so renderers reconcile by id without churn.
    /// </summary>
    public void ApplyOptimisticRead(SourceId source, SiteProjectId projectId)
    {
        // The flip must land on BOTH slots: a card tapped from search results lives in the
        // search snapshot, while the same row in the recent list lives in the recent one.
        foreach (var isSearch in new[] { false, true })
        {
            if (!_states.TryGetValue(new FeedKey(source, isSearch), out var state))
            {
                continue;
            }

            ApplyOptimisticReadToState(source, state, projectId);
        }

        // Single choke point for read-state propagation (reactive plan R4.2): every surface —
        // Home, Projects, Details, Search — flips reads through this overlay, so the
        // notification inbox/badge syncs here once instead of per page.
        _notifications?.SyncProjectReadState(new SourceProjectId(source, projectId), PlainBool.False);
    }

    private void ApplyOptimisticReadToState(SourceId source, SourceState state, SiteProjectId projectId)
    {
        lock (state.Gate)
        {
            // FEED BUG HUNT (dev74): the card-tap overlay — re-publishes under the SAME generation.
            Diag("FeedDiag.OptimisticRead", "A", new
            {
                source = source.ToString(),
                projectId = projectId.Primitive.Value,
                gen = state.Generation.Value,
                snapItems = state.Snapshot?.Items.Count ?? -1,
            });
            state.OptimisticReads.Add(projectId);
            state.OptimisticUnreads.Remove(projectId);
            if (state.Snapshot is { } snapshot)
            {
                var wasUnread = snapshot.Items.Any(item => item.ProjectId == projectId && item.IsUnread.Value);
                var items = ApplyOverlay(snapshot.Items, projectId);
                var counts = wasUnread
                    ? snapshot.Counts with { Unread = NonNegativeInt.From(PlainInt.From(Math.Max(0, snapshot.Counts.Unread.Value - 1))) }
                    : snapshot.Counts;
                PublishLocked(state, snapshot with { Items = items, Counts = counts });
            }
        }
    }

    /// <summary>
    /// Optimistic local flip in the other direction (swipe "mark unread"): the row shows unread
    /// NOW while the deferred DB write lands; the overlay is forgotten once a refine pass sees the
    /// row unread in the raw page. Mirrors <see cref="ApplyOptimisticRead"/> — same-generation
    /// re-publish, no generation bump, no flicker.
    /// </summary>
    public void ApplyOptimisticUnread(SourceId source, SiteProjectId projectId)
    {
        foreach (var isSearch in new[] { false, true })
        {
            if (!_states.TryGetValue(new FeedKey(source, isSearch), out var state))
            {
                continue;
            }

            ApplyOptimisticUnreadToState(state, projectId);
        }

        _notifications?.SyncProjectReadState(new SourceProjectId(source, projectId), PlainBool.True);
    }

    private void ApplyOptimisticUnreadToState(SourceState state, SiteProjectId projectId)
    {
        lock (state.Gate)
        {
            state.OptimisticUnreads.Add(projectId);
            state.OptimisticReads.Remove(projectId);
            if (state.Snapshot is { } snapshot)
            {
                var wasRead = snapshot.Items.Any(item => item.ProjectId == projectId && !item.IsUnread.Value);
                var items = ApplyUnreadOverlay(snapshot.Items, projectId);
                var counts = wasRead
                    ? snapshot.Counts with { Unread = NonNegativeInt.From(PlainInt.From(snapshot.Counts.Unread.Value + 1)) }
                    : snapshot.Counts;
                PublishLocked(state, snapshot with { Items = items, Counts = counts });
            }
        }
    }

    /// <summary>
    /// Lowest-priority sequential background refresh of every NON-active registered source, so the
    /// next morph is memory-hot and shows a skeleton only at a true cold start. The chain is
    /// cancelled when any newer interactive refresh supersedes it (see <see cref="RefreshAsync"/>).
    /// </summary>
    public Task PrefetchPeersAsync(SourceId activeSource)
    {
        CancellationTokenSource chain;
        lock (_prefetchGate)
        {
            if (_prefetchCts is { } previous)
            {
                try
                {
#pragma warning disable S6966, VSTHRD103 // Prefetch chain starts synchronously under the gate.
                    previous.Cancel();
#pragma warning restore S6966, VSTHRD103
                }
                catch (ObjectDisposedException)
                {
                    // Previous chain already disposed itself in finally.
                }
            }

            chain = _prefetchCts = new CancellationTokenSource();
        }

        return RunChainAsync(chain);

        async Task RunChainAsync(CancellationTokenSource prefetchCts)
        {
            try
            {
                foreach (var peer in _sources.Where(id => id != activeSource).ToList())
                {
                    if (prefetchCts.IsCancellationRequested)
                    {
                        return;
                    }

                    var existing = Peek(peer);
                    if (existing is { Generation.Value: > 0 } && _clock().Primitive.Value - existing.StampedAt.Primitive.Value < PeerPrefetchTtl)
                    {
                        continue; // already hot — don't spend the shared DB budget
                    }

                    try
                    {
                        await RefreshCoreAsync(peer, query: null, prefetchCts.Token, background: true).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return; // superseded mid-chain
                    }
                    catch (Exception ex)
                    {
                        _faultSink?.Invoke(PlainString.From("SourceFeedStore.PrefetchPeers"), ex);
                    }
                }
            }
            finally
            {
                // Self-clean under the same gate the supersession-cancel uses, so no thread can
                // Cancel() a disposed instance (cancel site also guards, belt-for-races).
                lock (_prefetchGate)
                {
                    if (ReferenceEquals(_prefetchCts, prefetchCts))
                    {
                        _prefetchCts = null;
                    }
                }

                prefetchCts.Dispose();
            }
        }
    }

    // -----------------------------------------------------------------
    // Internals
    // -----------------------------------------------------------------

    private sealed class SourceState
    {
        /// <summary>Writers-only lock; <see cref="Peek"/> never takes it.</summary>
        public readonly Lock Gate = new();

        /// <summary>The swapped pointer — volatile so lock-free readers see whole immutable snapshots.</summary>
        public volatile FeedSnapshot? Snapshot;

        /// <summary>Raw monotonic batch counter behind <see cref="Generation"/> (0 = provisional shell, ≥1 = a real apply).</summary>
        private long generation;

        /// <summary>The current batch counter, read atomically for the generation-checked apply guard.</summary>
        public NonNegativeLong Generation => NonNegativeLong.From(PlainLong.From(Volatile.Read(ref generation)));

        /// <summary>Advances the counter and returns the new generation (callers hold <c>Gate</c>).</summary>
        public NonNegativeLong IncrementGeneration() => NonNegativeLong.From(PlainLong.From(++generation));

        /// <summary>The query of the newest pending request (last-wins inside the coalesce window).</summary>
        public QueryString? RequestedQuery;

        public CancellationToken CallerToken;

        public PlainBool BatchRequested;

        /// <summary>True while the newest queued request is user intent (vs warm-peer prefetch).</summary>
        public PlainBool UserRequested;

        public Task? BatchLoop;

        /// <summary>The in-flight pass token; cancelled on supersession, replaced at each pass start.</summary>
        public CancellationTokenSource? RunCts;

        /// <summary>Project ids optimistically marked read whose DB write may not have landed yet — refine passes re-apply the overlay so unread never flickers back.</summary>
        public readonly HashSet<SiteProjectId> OptimisticReads = [];

        /// <summary>Project ids optimistically marked unread (swipe action) whose DB write may not have landed yet — mirrors <see cref="OptimisticReads"/>.</summary>
        public readonly HashSet<SiteProjectId> OptimisticUnreads = [];
    }

    private SourceState StateFor(SourceId source, bool isSearch) =>
        _states.GetOrAdd(new FeedKey(source, isSearch), static _ => new SourceState());

    /// <summary>
    /// The per-source batch loop: serve <c>BatchRequested</c> with one pass each, but only AFTER
    /// the <see cref="CoalesceWindow"/> goes quiet — requests arriving during the window merge into
    /// the same pass (last query wins). The loop exits (clearing <c>BatchLoop</c>) when nothing is
    /// pending; late requests restart it.
    /// </summary>
    private async Task RunBatchLoopAsync(SourceState state, SourceId source)
    {
        while (true)
        {
            QueryString? query;
            long generation;
            CancellationToken passToken;
            bool userInitiated;

            lock (state.Gate)
            {
                if (!state.BatchRequested.Value)
                {
                    state.BatchLoop = null;
                    return;
                }
            }

            // ---- coalescing quiet window (a supersession cancels it early; the burst is consumed below either way) ----
            CancellationTokenSource windowCts;
            lock (state.Gate)
            {
                windowCts = state.RunCts ??= new CancellationTokenSource();
            }

            try
            {
                await Task.Delay(CoalesceWindow, windowCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded / replaced — fall through; the consume step takes the NEWEST request.
            }

            CancellationTokenSource passCts;
            CancellationToken callerToken;
            lock (state.Gate)
            {
                if (!state.BatchRequested.Value)
                {
                    state.BatchLoop = null;
                    return;
                }

                query = state.RequestedQuery;
                userInitiated = state.UserRequested.Value;
                generation = state.IncrementGeneration().Value;
                callerToken = state.CallerToken;

                // Supersession of anything still running under the previous token, then install
                // this pass's token: the next user request cancels THIS one.
                var previousCts = state.RunCts;
                previousCts?.Cancel();
                previousCts?.Dispose();
                passCts = state.RunCts = new CancellationTokenSource();

                state.BatchRequested = PlainBool.False;
                state.UserRequested = PlainBool.False;
            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(passCts.Token, callerToken);
            passToken = linkedCts.Token;

            try
            {
                await RunPassAsync(state, source, query, generation, passToken, userInitiated).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded mid-queries — the newer request (if any) already re-queued; loop serves it.
            }
            catch (Exception ex)
            {
                _faultSink?.Invoke(PlainString.From("SourceFeedStore.BatchLoop"), ex);
            }
            finally
            {
                lock (state.Gate)
                {
                    if (ReferenceEquals(state.RunCts, passCts))
                    {
                        state.RunCts = null;
                    }
                }

                passCts.Dispose();
            }
        }
    }

    /// <summary>
    /// ONE query pass: run the existing bounded queries under the pass token, build the next
    /// snapshot completely, swap the pointer, fire <see cref="SnapshotUpdated"/>. Results are
    /// DROPPED (never applied) when the pass was superseded — the formal generation-checked batch
    /// apply that replaced the old <c>_loadRequestToken</c> guard.
    /// </summary>
    private async Task RunPassAsync(SourceState state, SourceId source, QueryString? query, long generation, CancellationToken token, bool userInitiated)
    {
        // Stale-while-revalidate: a USER-initiated refine pass over existing confirmed rows dims
        // them FIRST, so the UI shows "waiting for refine" instead of freezing on the old paint.
        // Machine-driven passes (pipeline events) skip the dim — they apply silently and must not
        // flicker rows to Stale nor double the SnapshotUpdated traffic per pass (RX-02).
        FeedSnapshot? before;
        lock (state.Gate)
        {
            before = state.Snapshot;
            if (userInitiated && before is { Generation.Value: > 0, Error: null } && before.Query == query && before.Items.Count > 0)
            {
                PublishLocked(state, DimToStale(before));
            }
        }

        var listTask = query is null
            ? _data.GetRecentAsync(source, RecentPageLimit, token)
            : _data.SearchAsync(source, query.Value, SearchPageLimit, token);
        var todayTask = _data.CountAddedTodayAsync(source, token);
        var trackedTask = query is null ? _data.CountTrackedAsync(source, token) : null;
        // The 24h discovery-rate KPI rides the SAME atomic swap as Tracked/Unread/Today — the
        // home page reads all four counters from one snapshot pointer, never a side query.
        var since24h = UtcTimestamp.From(UtcInstant.From(_clock().Primitive.Value.AddHours(-24)));
        var discoveredTask = query is null ? _data.CountDiscoveredSinceAsync(source, since24h, token) : null;

        var list = await listTask.ConfigureAwait(false);
        var today = await todayTask.ConfigureAwait(false);
        Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>? tracked = trackedTask is null ? null : await trackedTask.ConfigureAwait(false);
        Result<NonNegativeInt>? discovered = discoveredTask is null ? null : await discoveredTask.ConfigureAwait(false);

        // FEED BUG HUNT (dev74): what the DB actually answered, recorded OUTSIDE the gate so the
        // query truth is visible even when the apply below is dropped as superseded.
        Diag("FeedDiag.QueryResult", query is null ? "recent" : "search", new
        {
            source = source.ToString(),
            gen = generation,
            query = query?.ToString(),
            userInitiated,
            listError = list.IsError.Value ? list.Error.ExternalMessage.Value : null,
            listCount = list.IsOk.Value ? list.Value.Count : -1,
            head = list.IsOk.Value ? list.Value.Take(3).Select(static s => s.ProjectId.Primitive.Value).ToArray() : Array.Empty<long>(),
        });

        // ---- generation-checked apply: a superseded batch is dropped, never painted ----
        lock (state.Gate)
        {
            if (state.Generation.Value != generation || token.IsCancellationRequested)
            {
                Diag("FeedDiag.PassDropped", "A", new
                {
                    source = source.ToString(),
                    gen = generation,
                    currentGen = state.Generation.Value,
                    cancelled = token.IsCancellationRequested,
                });
                return;
            }

            if (list.IsError.Value)
            {
                var errorMessage = DiagnosticMessage.From(list.Error.ExternalMessage);
                // Broken page state: the LIST still exists — prior rows survive dimmed (if any),
                // plus the honest error copy a renderer shows with its retry affordance.
                var retained = before is { Generation.Value: > 0, Items.Count: > 0 }
                    ? DimToStale(before).Items
                    : new List<FeedItem> { FeedItem.Broken(source, errorMessage) };
                PublishLocked(state, new FeedSnapshot
                {
                    Source = source,
                    Items = retained,
                    Counts = before?.Counts ?? CountsSnapshot.Zero,
                    Generation = NonNegativeLong.From(PlainLong.From(generation)),
                    StampedAt = _clock(),
                    Freshness = SnapshotFreshness.Fresh,
                    Query = query,
                    Error = errorMessage,
                });
            }
            else
            {
                var items = list.Value
                    .Select(static summary => FeedItem.ConfirmedProject(summary))
                    .ToList();

                // Optimistic-read overlay: a card opened a moment ago must not flicker back to
                // unread while its deferred DB write has not landed. An overlay is forgotten ONLY
                // once the raw DB page itself shows the row read (never by the overlay's own
                // output — that would re-flicker the row on the following pass).
                if (state.OptimisticReads.Count > 0)
                {
                    var dbRead = list.Value.Where(static s => !s.IsUnread.Value).Select(static s => s.ProjectId).ToHashSet();
                    state.OptimisticReads.RemoveWhere(id => dbRead.Contains(id));

                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i].Summary is { IsUnread.Value: true } unread && state.OptimisticReads.Contains(unread.ProjectId))
                        {
                            items[i] = items[i] with { Summary = CloneRead(unread) };
                        }
                    }
                }

                // Mirror overlay for swipe "mark unread": an id leaves the set once the raw page
                // itself shows the row unread (never by the overlay's own output — same rule).
                if (state.OptimisticUnreads.Count > 0)
                {
                    var dbUnread = list.Value.Where(static s => s.IsUnread.Value).Select(static s => s.ProjectId).ToHashSet();
                    state.OptimisticUnreads.RemoveWhere(id => dbUnread.Contains(id));

                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i].Summary is { IsUnread.Value: false } read && state.OptimisticUnreads.Contains(read.ProjectId))
                        {
                            items[i] = items[i] with { Summary = CloneUnread(read) };
                        }
                    }
                }

                var counts = before?.Counts ?? CountsSnapshot.Zero;
                if (tracked is { } trackedResult && trackedResult.IsOk.Value)
                {
                    // The DB's unread total still counts rows whose mark-read write is deferred (or
                    // whose overlay was just applied); subtract the outstanding overlays so the
                    // badge never flickers back up while the queue drains. Outstanding unread
                    // overlays are DB-read rows the badge must count back in.
                    counts = counts with
                    {
                        Tracked = trackedResult.Value.Tracked,
                        Unread = NonNegativeInt.From(PlainInt.From(Math.Max(
                            0,
                            trackedResult.Value.Unread.Value - state.OptimisticReads.Count + state.OptimisticUnreads.Count))),
                    };
                }

                if (today.IsOk.Value)
                {
                    counts = counts with { Today = today.Value };
                }

                if (discovered is { } discoveredResult && discoveredResult.IsOk.Value)
                {
                    counts = counts with { DiscoveredLast24h = discoveredResult.Value };
                }

                PublishLocked(state, new FeedSnapshot
                {
                    Source = source,
                    Items = items,
                    Counts = counts,
                    Generation = NonNegativeLong.From(PlainLong.From(generation)),
                    StampedAt = _clock(),
                    Freshness = SnapshotFreshness.Fresh,
                    Query = query,
                });
            }
        }

        // Warm-peer prefetch runs AFTER the interactive apply landed, outside any lock, chained so
        // the next interactive refresh of any source supersedes (cancels) it.
        if (userInitiated && query is null)
        {
            _ = PrefetchPeersAsync(source);
        }
    }

    private static FeedSnapshot DimToStale(FeedSnapshot snapshot) =>
        snapshot with
        {
            Items = snapshot.Items
                .Select(static item => item.State == FeedRowState.Confirmed ? item with { State = FeedRowState.Stale } : item)
                .ToList(),
            Freshness = SnapshotFreshness.Stale,
        };

    private static ProjectSummary CloneRead(ProjectSummary summary)
    {
        // Shallow copy with the one flipped field: snapshot rows stay private to their snapshot;
        // never mutate an instance another consumer could observe.
        return new ProjectSummary
        {
            Source = summary.Source,
            ProjectId = summary.ProjectId,
            Title = summary.Title,
            Url = summary.Url,
            ClientName = summary.ClientName,
            ClientMeta = summary.ClientMeta,
            PublishTimeNumber = summary.PublishTimeNumber,
            PublishTimeText = summary.PublishTimeText,
            ProposalCount = summary.ProposalCount,
            ProposalCountText = summary.ProposalCountText,
            Budget = summary.Budget,
            DeliveryDays = summary.DeliveryDays,
            SkillsText = summary.SkillsText,
            Description = summary.Description,
            ProjectStatus = summary.ProjectStatus,
            IsUnread = PlainBool.False,
            EnrichmentStatus = summary.EnrichmentStatus,
            DiscoveredAt = summary.DiscoveredAt,
            EnrichedAt = summary.EnrichedAt,
        };
    }

    private static ProjectSummary CloneUnread(ProjectSummary summary)
    {
        // Mirror of CloneRead for the swipe "mark unread" overlay.
        return new ProjectSummary
        {
            Source = summary.Source,
            ProjectId = summary.ProjectId,
            Title = summary.Title,
            Url = summary.Url,
            ClientName = summary.ClientName,
            ClientMeta = summary.ClientMeta,
            PublishTimeNumber = summary.PublishTimeNumber,
            PublishTimeText = summary.PublishTimeText,
            ProposalCount = summary.ProposalCount,
            ProposalCountText = summary.ProposalCountText,
            Budget = summary.Budget,
            DeliveryDays = summary.DeliveryDays,
            SkillsText = summary.SkillsText,
            Description = summary.Description,
            ProjectStatus = summary.ProjectStatus,
            IsUnread = PlainBool.True,
            EnrichmentStatus = summary.EnrichmentStatus,
            DiscoveredAt = summary.DiscoveredAt,
            EnrichedAt = summary.EnrichedAt,
        };
    }

    private static IReadOnlyList<FeedItem> ApplyOverlay(IReadOnlyList<FeedItem> items, SiteProjectId projectId)
    {
        var changed = false;
        var next = new List<FeedItem>(items.Count);
        foreach (var item in items)
        {
            if (item.ProjectId == projectId && item.Summary is { IsUnread.Value: true } summary)
            {
                next.Add(item with { Summary = CloneRead(summary) });
                changed = true;
            }
            else
            {
                next.Add(item);
            }
        }

        return changed ? next : items;
    }

    private static IReadOnlyList<FeedItem> ApplyUnreadOverlay(IReadOnlyList<FeedItem> items, SiteProjectId projectId)
    {
        var changed = false;
        var next = new List<FeedItem>(items.Count);
        foreach (var item in items)
        {
            if (item.ProjectId == projectId && item.Summary is { IsUnread.Value: false } summary)
            {
                next.Add(item with { Summary = CloneUnread(summary) });
                changed = true;
            }
            else
            {
                next.Add(item);
            }
        }

        return changed ? next : items;
    }

    private static FeedSnapshot BuildProvisionalShell(SourceId source, QueryString? query) =>
        new()
        {
            Source = source,
            Items = Enumerable.Range(0, ProvisionalSkeletonRows.Value).Select(_ => FeedItem.Provisional(source)).ToList(),
            Counts = CountsSnapshot.Zero,
            Generation = NonNegativeLong.Zero,
            StampedAt = UtcTimestamp.From(UtcInstant.From(DateTimeOffset.MinValue)),
            Freshness = SnapshotFreshness.Cold,
            Query = query,
        };

    /// <summary>Build-next is complete by the time this is called: swap the pointer and fire. Caller holds <c>state.Gate</c>; the event itself is marshalled so no subscriber work runs under the lock.</summary>
    private void PublishLocked(SourceState state, FeedSnapshot snapshot)
    {
        state.Snapshot = snapshot; // volatile write — the single pointer swap
        // FEED BUG HUNT (dev74): every published snapshot recorded — the one choke point every
        // feed row list passes through, so a collapsed list must appear here or not at all.
        Diag("FeedDiag.Publish", snapshot.Query is null ? "recent" : "search", new
        {
            source = snapshot.Source.ToString(),
            gen = snapshot.Generation.Value,
            query = snapshot.Query?.ToString(),
            items = snapshot.Items.Count,
            provisional = snapshot.IsProvisional.Value,
            freshness = snapshot.Freshness.ToString(),
            error = snapshot.Error?.ToString(),
            subs = SnapshotUpdated is null ? 0 : SnapshotUpdated.GetInvocationList().Length,
        });
        var handler = SnapshotUpdated;
        if (handler is null)
        {
            return;
        }

        _marshal(() =>
        {
            var currentHandler = SnapshotUpdated;
            if (currentHandler is null)
            {
                return;
            }

            // Each subscriber is isolated: one handler touching a disposed page/handler scope must
            // neither starve the subscribers after it nor fault the publish itself.
            foreach (var subscriber in currentHandler.GetInvocationList())
            {
                try
                {
                    ((Action<FeedSnapshot>)subscriber)(snapshot);
                }
                catch (Exception ex)
                {
                    _faultSink?.Invoke(PlainString.From("SourceFeedStore.SnapshotUpdated"), ex);
                }
            }
        });
    }
}
