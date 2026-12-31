using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline.DiffEngine;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <inheritdoc cref="IPollService"/>
public sealed class PollService : IPollService
{
    private readonly ISourceDiscovery _discovery;
    private readonly DiffEngine.DiffEngine _diffEngine;
    private readonly DiscoveryQueue _discoveryQueue;
    private readonly InFlightTracker _inFlightTracker;
    private readonly IProjectRepository _projectRepository;
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallionCoordinator;
    private readonly SourcePipelineStatus _status;
    private readonly TokenBucketRateLimiter _rateLimiter;
    /// <summary>Null when this source ships no own-profile read, or reads it on a cadence of zero.</summary>
    private readonly ProfileCrawlRunner? _profileCrawls;
    private readonly Action? _maintenance;
    private readonly TimeProvider _clock;
    private readonly Func<IReadOnlyList<(SourceProjectId ProjectId, ProjectSummary Summary)>, CancellationToken, Task<Result<PlainBool>>>? _commitDiscoveryBatchAsync;
    private DateTime _lastMaintenanceCheckUtc = DateTime.MinValue;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private readonly SemaphoreSlim _checkNowSignal = new(0);
    private volatile bool _isPaused;

    /// <summary>
    /// Poll interval in seconds. Settable at runtime (see <c>SettingsViewModel</c>); the loop
    /// re-reads this value on every tick instead of capturing it once at startup.
    /// </summary>
    public PollIntervalSeconds PollIntervalSeconds { get; set; } = SourceCadence.DefaultPollIntervalSeconds;

    /// <summary>Current observable status, mirrored to the tray icon (see <c>TrayIconService</c>).</summary>
    public PollServiceStatus Status { get; private set; } = PollServiceStatus.Idle;

    /// <summary>Raised whenever <see cref="Status"/> changes, so the tray icon can react live.</summary>
    public event Action<PollServiceStatus>? StatusChanged;

    /// <summary>Whether the periodic loop is currently paused (manually, via the tray icon).</summary>
    public PlainBool IsPaused => PlainBool.From(_isPaused);

    /// <summary>
    /// Optional query parameters (e.g. category=development&amp;sort=latest) appended to
    /// the polled source's listing URL. Settable at runtime. The string is source-shaped —
    /// this service never interprets it.
    /// </summary>
    public QueryString QueryParams { get; set; } = QueryString.Empty;

    public PollService(
        ISourceDiscovery discovery,
        DiffEngine.DiffEngine diffEngine,
        DiscoveryQueue discoveryQueue,
        InFlightTracker inFlightTracker,
        IProjectRepository projectRepository,
        SourcePipelineStatus status,
        TokenBucketRateLimiter rateLimiter,
        Action? maintenance = null,
        ProfileCrawlRunner? profileCrawls = null,
        TimeProvider? clock = null,
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null,
        Func<IReadOnlyList<(SourceProjectId ProjectId, ProjectSummary Summary)>, CancellationToken, Task<Result<PlainBool>>>? commitDiscoveryBatchAsync = null)
    {
        _maintenance = maintenance;
        _discovery = discovery;
        _diffEngine = diffEngine;
        _discoveryQueue = discoveryQueue;
        _inFlightTracker = inFlightTracker;
        _projectRepository = projectRepository;
        _status = status;
        _rateLimiter = rateLimiter;
        _profileCrawls = profileCrawls;
        _clock = clock ?? TimeProvider.System;
        _medallionCoordinator = medallionCoordinator;
        _commitDiscoveryBatchAsync = commitDiscoveryBatchAsync;
    }

    public Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default)
    {
        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loopTask = RunLoopAsync(_loopCts.Token);
        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
        }
        if (_loopTask is not null)
        {
            await _loopTask.ConfigureAwait(false);
        }

        _loopCts?.Dispose();
        _loopCts = null;
        _loopTask = null;
    }

    /// <summary>Toggles the paused flag (wired to the tray icon's "Pause / Resume" menu entry).</summary>
    public void SetPaused(PlainBool paused) => _isPaused = paused.Value;

    /// <summary>
    /// False while the user has this platform switched off in Settings. Unlike <see cref="IsPaused"/>
    /// this is NOT overridden by a forced "check now": a platform that is off must not contact its
    /// site at all — the feed says why nothing is arriving instead. The loop keeps ticking (cheaply)
    /// so re-enabling resumes on the next tick without a restart.
    /// </summary>
    public PlainBool PlatformEnabled { get; set; } = PlainBool.True;

    /// <summary>Forces an immediate poll cycle outside of the regular timer, without waiting for the next tick.</summary>
    public void RequestCheckNow()
    {
        if (_checkNowSignal.CurrentCount == 0)
        {
            _checkNowSignal.Release();
        }
    }

    /// <inheritdoc/>
    public Task<Result<ProfileSnapshot?>> SyncProfileNowAsync(CancellationToken cancellationToken = default) =>
        _profileCrawls?.RunNowAsync(cancellationToken)
        ?? Task.FromResult(Result<ProfileSnapshot?>.Ok(null));

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "Expected OperationCanceledException on StopAsync ends the loop silently")]
    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Run an immediate first poll rather than waiting a full interval on startup,
            // unless the service is already paused (e.g. from a persisted preference) or its platform
            // is switched off.
            if (PlatformEnabled.Value && !_isPaused)
            {
                ReportCycle(await PollOnceAsync(cancellationToken).ConfigureAwait(false));
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                using var tickDelayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delayTask = Task.Delay(TimeSpan.FromSeconds(Math.Max(1, PollIntervalSeconds.Primitive.Value)), tickDelayCts.Token);
                var checkNowTask = _checkNowSignal.WaitAsync(tickDelayCts.Token);

                var completed = await Task.WhenAny(delayTask, checkNowTask).ConfigureAwait(false);
                var loser = ReferenceEquals(completed, delayTask) ? checkNowTask : delayTask;
                await tickDelayCts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await loser.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected: the losing wait was canceled as soon as the winner completed.
                }

                if (completed.IsCanceled)
                {
                    break;
                }

                // "Check now" (tray menu / footer refresh button) must force a cycle even while
                // paused - it used to be silently swallowed by the same "!_isPaused" guard as the
                // regular timer tick, which is exactly why clicking it while paused looked like
                // the button did nothing. A regular timer tick still honours the pause.
                var isManualCheckNow = completed == checkNowTask;
                if (PlatformEnabled.Value && (isManualCheckNow || !_isPaused))
                {
                    // The loop used to discard this Result entirely, which is the exact point where a
                    // permanent listing failure became invisible. Every cycle now reports its outcome.
                    ReportCycle(await PollOnceAsync(cancellationToken).ConfigureAwait(false));
                }

                if (_clock.GetUtcNow().UtcDateTime - _lastMaintenanceCheckUtc >= TimeSpan.FromHours(12))
                {
                    _lastMaintenanceCheckUtc = _clock.GetUtcNow().UtcDateTime;
                    // Off the loop thread, as before the Engine extraction: the desktop's maintenance
                    // step is AppPaths.PurgeOldLogs(7), which walks every sibling version folder.
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            _maintenance?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            EngineCrashReporter.Report(PlainString.From("PollService.Maintenance"), ex);
                        }
                    }, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on StopAsync - the loop simply ends.
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report(PlainString.From("PollService.RunLoopAsync.Fatal"), ex);
        }
    }

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation rethrown, not swallowed")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Listing/diff failures and unexpected exceptions surfaced as Result<NonNegativeInt>.Err")]
    public async Task<Result<NonNegativeInt>> PollOnceAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            SetStatus(PollServiceStatus.Polling);
            // Radar discovery tier: the scanning segment runs for as long as this flag is set.
            _status.IsScanning = PlainBool.True;
            _status.LastScanAttemptedAt = UtcTimestamp.Now(_clock);
            _status.ScanAttemptCount = NonNegativeInt.From(PlainInt.From(_status.ScanAttemptCount.Value + 1));
            _status.ScanIntervalSeconds = PollIntervalSeconds;
            _status.DiscoveryProgress = UnitIntervalDouble.From(PlainDouble.From(0.1)); // Start pulse
            await _rateLimiter.WaitForTokenAsync(cancellationToken).ConfigureAwait(false);

            _status.DiscoveryProgress = UnitIntervalDouble.From(PlainDouble.From(0.3));
            var listingResult = await _discovery.DiscoverAsync(QueryParams, cancellationToken).ConfigureAwait(false);

            // The temporary debug delay that used to sit here has been removed: it only ever
            // delayed the *listing* fetch, never the enrichment workers' detail fetches, which is
            // why a burst of ~20 requests could still go out inside ten seconds while this delay
            // was in place. Request spacing now belongs entirely to TokenBucketRateLimiter, the one
            // place every outbound request passes through.
            if (listingResult.IsError.Value)
            {
                _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                _status.IsScanning = PlainBool.False;
                Fail(listingResult.Error, "PollService.FetchListing");
                return Result<NonNegativeInt>.Err(listingResult.Error);
            }

            _status.DiscoveryProgress = UnitIntervalDouble.From(PlainDouble.From(0.6));
            _status.IsSnapshotActive = PlainBool.True; // Trigger Radar Sweep
            var diffResult = await _diffEngine.DiffAsync(listingResult.Value, cancellationToken).ConfigureAwait(false);
            _status.IsSnapshotActive = PlainBool.False;

            if (diffResult.IsError.Value)
            {
                _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                _status.IsScanning = PlainBool.False;
                Fail(diffResult.Error, "PollService.Diff");
                return Result<NonNegativeInt>.Err(diffResult.Error);
            }

            _status.DiscoveryProgress = UnitIntervalDouble.From(PlainDouble.From(0.9));

            var summariesById = listingResult.Value
                .Where(summary => summary.ProjectId.Primitive.Value > 0)
                .GroupBy(summary => new SourceProjectId(summary.Source, summary.ProjectId))
                .ToDictionary(group => group.Key, group => group.First());

            var candidates = new List<(SourceProjectId ProjectId, ProjectSummary Summary)>();
            foreach (var projectId in diffResult.Value.NewProjectIds)
            {
                if (!summariesById.TryGetValue(projectId, out var summary))
                {
                    InteractionLogger.Mark(PlainString.From("PollService.MissingSummary"), PlainString.From("B"), new { projectId });
                    continue;
                }

                if (!_inFlightTracker.TryMarkInFlight(projectId).Value)
                {
                    // Race with another poll cycle/worker - already claimed, skip.
                    continue;
                }

                candidates.Add((projectId, summary));
            }

            var enqueued = 0;
            if (candidates.Count > 0)
            {
                var queueTransferred = new HashSet<SourceProjectId>();
                try
                {
                    if (_medallionCoordinator is not null)
                    {
                        // ADR-0024 single-txn discovery commit: backlog + Bronze + Silver rows
                        // commit together in one BEGIN IMMEDIATE transaction via SqliteWriteBarrier
                        // before any item is handed to the in-memory discovery queue.
                        var summariesBatch = new List<ProjectSummary>(candidates.Count);
                        foreach (var (_, summary) in candidates)
                        {
                            summariesBatch.Add(summary);
                        }

                        var batchResult = await _medallionCoordinator
                            .CommitSummaryBatchAsync(summariesBatch, addToBacklog: true, cancellationToken)
                            .ConfigureAwait(false);
                        if (batchResult.IsError.Value)
                        {
                            _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                            _status.IsScanning = PlainBool.False;
                            Fail(batchResult.Error, "PollService.CommitDiscoveryBatch");
                            return Result<NonNegativeInt>.Err(batchResult.Error);
                        }

                        foreach (var (projectId, summary) in candidates)
                        {
                            await _discoveryQueue.EnqueueAsync(projectId, cancellationToken).ConfigureAwait(false);
                            queueTransferred.Add(projectId);

                            // Radar: detection pulse -> token -> queue slot; the ring grows on arrival.
                            _status.NotifyProjectDiscovered(projectId, summary.Title.Primitive);
                            _status.UpdateQueueCount(_discoveryQueue.Count);
                            enqueued++;
                        }
                    }
                    else if (_commitDiscoveryBatchAsync is not null)
                    {
                        // Caller-supplied single-txn discovery batch commit (non-medallion hosts/tests).
                        var batchResult = await _commitDiscoveryBatchAsync(candidates, cancellationToken).ConfigureAwait(false);
                        if (batchResult.IsError.Value)
                        {
                            _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                            _status.IsScanning = PlainBool.False;
                            Fail(batchResult.Error, "PollService.CommitDiscoveryBatch");
                            return Result<NonNegativeInt>.Err(batchResult.Error);
                        }

                        foreach (var (projectId, summary) in candidates)
                        {
                            await _discoveryQueue.EnqueueAsync(projectId, cancellationToken).ConfigureAwait(false);
                            queueTransferred.Add(projectId);

                            // Radar: detection pulse -> token -> queue slot; the ring grows on arrival.
                            _status.NotifyProjectDiscovered(projectId, summary.Title.Primitive);
                            _status.UpdateQueueCount(_discoveryQueue.Count);
                            enqueued++;
                        }
                    }
                    else
                    {
                        // Legacy per-item fallback when no medallion coordinator or batch delegate is wired.
                        foreach (var (projectId, summary) in candidates)
                        {
                            // Add to persistent backlog before enqueuing in memory. If this fails,
                            // no summary may be committed: the next diff would otherwise skip the
                            // project even though no recovery row exists.
                            var backlogResult = await _projectRepository.AddToBacklogAsync(projectId, cancellationToken).ConfigureAwait(false);
                            if (backlogResult.IsError.Value)
                            {
                                _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                                _status.IsScanning = PlainBool.False;
                                Fail(backlogResult.Error, "PollService.AddToBacklog");
                                return Result<NonNegativeInt>.Err(backlogResult.Error);
                            }

                            // FIX: Discovery summaries must be persisted immediately, otherwise they only
                            // hit the DB after enrichment (which might be minutes later or never).
                            var summaryResult = await _projectRepository.InsertSummaryAsync(summary, cancellationToken).ConfigureAwait(false);
                            if (summaryResult.IsError.Value)
                            {
                                _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                                _status.IsScanning = PlainBool.False;
                                Fail(summaryResult.Error, "PollService.InsertSummary");
                                return Result<NonNegativeInt>.Err(summaryResult.Error);
                            }

                            await _discoveryQueue.EnqueueAsync(projectId, cancellationToken).ConfigureAwait(false);
                            queueTransferred.Add(projectId);

                            // Radar: detection pulse -> token -> queue slot; the ring grows on arrival.
                            _status.NotifyProjectDiscovered(projectId, summary.Title.Primitive);
                            _status.UpdateQueueCount(_discoveryQueue.Count);
                            enqueued++;
                        }
                    }
                }
                finally
                {
                    foreach (var (projectId, _) in candidates)
                    {
                        if (!queueTransferred.Contains(projectId))
                        {
                            // The worker owns the marker only after the queue accepts the item.
                            // Persistence/cancellation failures must leave the project retryable.
                            _inFlightTracker.MarkComplete(projectId);
                        }
                    }
                }
            }

            SetStatus(enqueued > 0 ? PollServiceStatus.BacklogDraining : PollServiceStatus.Idle);
            _status.DiscoveryProgress = UnitIntervalDouble.One;
            // "Saw 41 projects, 0 of them new" is a completely different story from "the request
            // failed", and the UI could not tell them apart before.
            _status.NotifyScanSucceeded(
                NonNegativeInt.From(PlainInt.From(summariesById.Count)),
                NonNegativeInt.From(PlainInt.From(enqueued)));

            // v4 R2.8: the own-profile read rides this loop rather than owning a timer of its own, so it
            // inherits the platform gate, the pause, «check now» and the shared rate limiter. Reached
            // only on a cycle that actually succeeded, so a failing listing never spends a profile
            // request on top of its own retries; the runner decides whether the interval has elapsed.
            if (_profileCrawls is not null)
            {
                await _profileCrawls.RunIfDueAsync(cancellationToken).ConfigureAwait(false);
            }
            _ = Task.Delay(1000, cancellationToken).ContinueWith(_ =>
            {
                _status.DiscoveryProgress = UnitIntervalDouble.Zero;
                _status.IsScanning = PlainBool.False;
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(enqueued)));
        }
        catch (OperationCanceledException)
        {
            _status.IsScanning = PlainBool.False;
            throw;
        }
        catch (Exception ex)
        {
            _status.IsScanning = PlainBool.False;
            SetStatus(PollServiceStatus.Error);
            var error = PollErrors.ListingFetchFailed(ex);
            Fail(error, "PollService.Unexpected");
            return Result<NonNegativeInt>.Err(error);
        }
    }

    /// <summary>Logs a failing cycle and publishes it to the UI. Never swallow a poll failure again.</summary>
    private void Fail(DomainError error, string checkpoint)
    {
        SetStatus(PollServiceStatus.Error);
        InteractionLogger.Failure(PlainString.From(checkpoint), error, new { PollIntervalSeconds = PollIntervalSeconds.Primitive.Value, ScanAttemptCount = _status.ScanAttemptCount.Value });
        _status.NotifyScanFailed(error);
    }

    /// <summary>
    /// Last line of defence: whatever <see cref="PollOnceAsync"/> returns is accounted for, so a
    /// future failure path that forgets to call <see cref="Fail"/> still leaves a trace in the log.
    /// </summary>
    private static void ReportCycle(Result<NonNegativeInt> cycle)
    {
        if (cycle.IsError.Value)
        {
            InteractionLogger.Failure(PlainString.From("PollService.Cycle"), cycle.Error);
        }
    }

    private void SetStatus(PollServiceStatus status)
    {
        if (Status == status)
        {
            return;
        }

        Status = status;
        StatusChanged?.Invoke(status);
    }
}

/// <summary>
/// Coarse-grained pipeline health/activity signal, mirrored 1:1 onto <see cref="MostaqlK.UI.TrayIcon.TrayIconState"/>.
/// </summary>
public enum PollServiceStatus
{
    Idle,
    Polling,
    BacklogDraining,
    Error
}
