using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline.WorkerPool;

/// <summary>
/// A single long-lived loop that pulls project IDs off the <see cref="DiscoveryQueue"/>
/// and enriches them via <see cref="IEnrichmentService"/>, one at a time.
/// </summary>
public sealed class EnrichmentWorker
{
    // Per system-components.md #6: exponential backoff 1m/2m/4m/8m, capped at 15m, max 5 attempts.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(4),
        TimeSpan.FromMinutes(8),
        TimeSpan.FromMinutes(15),
    ];

    private readonly NonNegativeInt _workerId;
    private readonly DiscoveryQueue _discoveryQueue;
    private readonly IEnrichmentService _enrichmentService;
    private readonly InFlightTracker _inFlightTracker;
    private readonly IProjectRepository _projectRepository;
    private readonly IOwnerRepository _ownerRepository;
    private readonly IProjectBidderRepository? _bidderRepository;
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallionCoordinator;
    private readonly SourcePipelineStatus _status;
    private readonly INotificationDispatcher _notificationDispatcher;
    private readonly IFeatureFlagEvaluator? _featureFlags;
    private readonly Func<CancellationToken, Task>? _waitUntilEnabledAsync;
    private readonly Func<SourceProjectId, PositiveInt, UtcInstant, PlainBool>? _scheduleRetry;
    private readonly Func<SourceProjectId, PositiveInt>? _takeAttempt;
    private readonly TimeProvider _clock;

    private readonly record struct EnrichmentOutcome(bool Success, DomainError? Error = null, bool Terminal = false, bool DeferredToRetryWheel = false);

    /// <summary>True while this pipeline's platform is switched off in Settings.</summary>
    private readonly Func<PlainBool> _platformSuspended;

    public EnrichmentWorker(
        NonNegativeInt workerId,
        DiscoveryQueue discoveryQueue,
        IEnrichmentService enrichmentService,
        InFlightTracker inFlightTracker,
        IProjectRepository projectRepository,
        IOwnerRepository ownerRepository,
        IProjectBidderRepository? bidderRepository,
        SourcePipelineStatus status,
        INotificationDispatcher notificationDispatcher,
        Func<PlainBool> platformSuspended,
        CancellationToken dequeueToken,
        CancellationToken processingToken,
        IFeatureFlagEvaluator? featureFlags = null,
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null,
        Func<CancellationToken, Task>? waitUntilEnabledAsync = null,
        Func<SourceProjectId, PositiveInt, UtcInstant, PlainBool>? scheduleRetry = null,
        Func<SourceProjectId, PositiveInt>? takeAttempt = null,
        TimeProvider? clock = null)
    {
        _workerId = workerId;
        _discoveryQueue = discoveryQueue;
        _enrichmentService = enrichmentService;
        _inFlightTracker = inFlightTracker;
        _projectRepository = projectRepository;
        _ownerRepository = ownerRepository;
        _bidderRepository = bidderRepository;
        _status = status;
        _notificationDispatcher = notificationDispatcher;
        _platformSuspended = platformSuspended;
        _featureFlags = featureFlags;
        _medallionCoordinator = medallionCoordinator;
        _waitUntilEnabledAsync = waitUntilEnabledAsync;
        _scheduleRetry = scheduleRetry;
        _takeAttempt = takeAttempt;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>
    /// Holds a switched-off platform's work instead of dropping it: the item waits on an
    /// event-driven signal (no network work, no radar activity, no busy-poll delay, nothing
    /// removed from the persistent backlog), so re-enabling resumes immediately.
    /// </summary>
    private async Task WaitForPlatformEnabledAsync(CancellationToken cancellationToken)
    {
        if (_waitUntilEnabledAsync is not null)
        {
            await _waitUntilEnabledAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_platformSuspended().Value)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task RunAsync(CancellationToken dequeueToken, CancellationToken processingToken)
    {
        try
        {
            await foreach (var item in _discoveryQueue.ReadAllAsync(dequeueToken).ConfigureAwait(false))
            {
                var projectId = item.Project;
                NonNegativeLong assignmentToken = NonNegativeLong.Zero;
                var inFlightTransferredToRetry = false;
                try
                {
                    // Phase 6 split the queue element into (project, kind) so bidder-batch resolution
                    // can ride this pool and its limiter. The resolver itself is not shipped yet, so an
                    // item of that kind must NOT be quietly processed as detail work: it is answered
                    // with a visible no-op. Nothing enqueues one today (held by a ParserTests gate),
                    // and when the resolver lands this branch becomes its dispatch.
                    if (item.Kind != EnrichmentKind.Detail)
                    {
                        InteractionLogger.Mark(PlainString.From("EnrichmentWorker.KindUnrouted"), PlainString.From("S"), new { kind = item.Kind.ToString(), projectId });
                        _status.UpdateQueueCount(_discoveryQueue.Count);
                        continue;
                    }

                    // A switched-off platform does no network work: hold the item here (before the
                    // radar even shows it picked up) rather than discarding it.
                    await WaitForPlatformEnabledAsync(processingToken).ConfigureAwait(false);

                    // Radar: the queued project token travels to this worker's segment, then the
                    // segment activates - the user can see *which* worker picked the project up.
                    _status.NotifyProjectAssignedToWorker(_workerId, projectId);
                    assignmentToken = _status.CurrentWorkerAssignmentToken(_workerId);
                    _status.UpdateWorkerState(_workerId, WorkerState.Processing);
                    _status.UpdateQueueCount(_discoveryQueue.Count);
                    var outcome = await ProcessAsync(projectId, processingToken).ConfigureAwait(false);
                    if (outcome.Success)
                    {
                        var removed = await _projectRepository.RemoveFromBacklogAsync(projectId, processingToken).ConfigureAwait(false);
                        if (removed.IsError.Value)
                        {
                            throw new InvalidOperationException(removed.Error.InternalMessage.Value, removed.Error.Cause);
                        }

                        _status.UpdateWorkerState(_workerId, WorkerState.Completed);
                        _status.NotifyProjectEnrichmentFinished(projectId, PlainBool.True);
                    }
                    else if (outcome.DeferredToRetryWheel)
                    {
                        // Worker slot is released immediately while the retry wheel holds this
                        // project's in-flight ownership until its backoff expires.
                        inFlightTransferredToRetry = true;
                        var marked = await _projectRepository.MarkBacklogFailedAsync(
                            projectId,
                            outcome.Error!,
                            FailureDisposition.Retryable,
                            processingToken).ConfigureAwait(false);
                        if (marked.IsError.Value)
                        {
                            InteractionLogger.Failure(PlainString.From("EnrichmentWorker.MarkBacklogFailed"), marked.Error, new { projectId });
                        }

                        _status.UpdateWorkerState(_workerId, WorkerState.Error);
                    }
                    else
                    {
                        var marked = await _projectRepository.MarkBacklogFailedAsync(
                            projectId,
                            outcome.Error!,
                            outcome.Terminal ? FailureDisposition.Terminal : FailureDisposition.Retryable,
                            processingToken).ConfigureAwait(false);
                        if (marked.IsError.Value)
                        {
                            InteractionLogger.Failure(PlainString.From("EnrichmentWorker.MarkBacklogFailed"), marked.Error, new { projectId });
                        }

                        _status.UpdateWorkerState(_workerId, WorkerState.Error);
                        _status.NotifyProjectEnrichmentFinished(projectId, PlainBool.False);
                    }
                }
                catch (OperationCanceledException)
                {
                    // App shutdown: leave the loop without marking the worker as failed.
                    throw;
                }
                catch (Exception ex)
                {
                    // A single project's failure must not cost the app a worker or its backlog row.
                    _status.UpdateWorkerState(_workerId, WorkerState.Error);
                    _status.NotifyProjectEnrichmentFinished(projectId, PlainBool.False);
                    var error = EnrichErrors.Unexpected(projectId, ex);
                    InteractionLogger.Failure(PlainString.From("EnrichmentWorker.Unexpected"), error, new { WorkerId = _workerId, ProjectId = projectId });
                    EngineCrashReporter.Report(PlainString.From("EnrichmentWorker.Unexpected"), ex, new { WorkerId = _workerId, ProjectId = projectId });
                    var marked = await _projectRepository.MarkBacklogFailedAsync(projectId, error, FailureDisposition.Retryable, processingToken).ConfigureAwait(false);
                    if (marked.IsError.Value)
                    {
                        InteractionLogger.Failure(PlainString.From("EnrichmentWorker.MarkBacklogFailed"), marked.Error, new { projectId });
                    }
                }
                finally
                {
                    // Give a moment for the Completed/Error state to be visible before returning to Idle,
                    // guarded by assignment token so a new job on this worker is never cleared.
                    var capturedToken = assignmentToken;
                    _ = Task.Delay(2000, processingToken).ContinueWith(_ =>
                    {
                        try
                        {
                            _status.ResetWorkerToIdleIfTokenMatches(_workerId, capturedToken);
                        }
                        catch (Exception ex)
                        {
                            InteractionLogger.Fault(PlainString.From("EnrichmentWorker.IdleReset"), ex);
                        }
                    }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

                    _status.UpdateQueueCount(_discoveryQueue.Count);
                    if (!inFlightTransferredToRetry)
                    {
                        // Hard rule per In-Flight Tracker spec: released on completion/failure,
                        // or transferred cleanly to the retry wheel which releases it on drop/stop.
                        _inFlightTracker.MarkComplete(projectId);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on cancellation
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report(PlainString.From("EnrichmentWorker.RunAsync.Fatal"), ex, new { WorkerId = _workerId });
        }
    }

    /// <summary>
    /// Stores the offer rows the detail page carried, for THIS source and THIS site project only.
    /// An empty list is deliberately not written: a crawl that found no offers is evidence about the
    /// attempt, and R2.8's rule that a failed read never replaces a good one applies here too — the
    /// rivals already on file stay until a crawl that actually sees offers lands.
    /// </summary>
    /// <summary>Legacy direct-to-Silver detail commit (non-medallion hosts).</summary>
    private async Task<Result<PlainBool>> CommitDetailsLegacyAsync(
        ProjectDetails details, SourceProjectId projectId, CancellationToken cancellationToken)
    {
        if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
        {
            var ownerResult = await _ownerRepository.UpsertAsync(details.Owner, cancellationToken).ConfigureAwait(false);
            if (ownerResult.IsError.Value)
            {
                InteractionLogger.Failure(PlainString.From("EnrichmentWorker.OwnerUpsertFailed"), ownerResult.Error, new { projectId });
                return Result<PlainBool>.Err(ownerResult.Error);
            }
        }

        var upsertResult = await _projectRepository.UpsertDetailsAsync(details, cancellationToken).ConfigureAwait(false);
        if (upsertResult.IsError.Value || details.Bidders.Count == 0 || _bidderRepository is null)
        {
            return upsertResult;
        }

        var biddersResult = await _bidderRepository.ReplaceForProjectAsync(
            details.Source, details.ProjectId, details.Bidders, cancellationToken: cancellationToken).ConfigureAwait(false);
        return biddersResult.IsError.Value
            ? Result<PlainBool>.Err(biddersResult.Error)
            : Result<PlainBool>.Ok(PlainBool.True);
    }

    private async Task PersistBiddersAsync(ProjectDetails details, SourceProjectId projectId, CancellationToken cancellationToken)
    {
        if (_bidderRepository is null || details.Bidders.Count == 0)
        {
            return;
        }

        if (_featureFlags is not null && !_featureFlags.IsEnabled(MostaqlKFlags.OpsAnalyticsBidHistory).Value)
        {
            InteractionLogger.Mark(
                PlainString.From("EnrichmentWorker.BiddersDisabledByFlag"),
                PlainString.From("S"),
                new { projectId, flag = MostaqlKFlags.OpsAnalyticsBidHistory.ToString() });
            return;
        }

        var stored = await _bidderRepository.ReplaceForProjectAsync(
            projectId.Source, projectId.ProjectId, details.Bidders, cancellationToken).ConfigureAwait(false);
        if (!stored.IsOk.Value)
        {
            // A bidder write failing cannot lose the project the user is waiting for: the details row
            // already landed, so this is reported and the loop continues.
            InteractionLogger.Failure(PlainString.From("EnrichmentWorker.BiddersStored"), stored.Error, new { projectId, rows = details.Bidders.Count });
        }
        else
        {
            InteractionLogger.Mark(PlainString.From("EnrichmentWorker.BiddersStored"), PlainString.From("D"), new { projectId, rows = stored.Value });
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Per-project enrichment and persistence failures returned as durable backlog outcomes")]
    private async Task<EnrichmentOutcome> ProcessAsync(SourceProjectId projectId, CancellationToken cancellationToken)
    {
        var attempt = _takeAttempt?.Invoke(projectId).Value ?? 1;
        InteractionLogger.Mark(PlainString.From("EnrichmentWorker.AttemptStart"), PlainString.From("D"), new { projectId, attempt });
        var result = await _enrichmentService.EnrichAsync(projectId, cancellationToken).ConfigureAwait(false);
        ProjectDetails details;
        if (result.IsOk.Value)
        {
            details = result.Value;
            InteractionLogger.Mark(PlainString.From("EnrichmentWorker.FetchSuccess"), PlainString.From("D"), new { projectId, title = details.Title });
        }
        else
        {
            var lastError = result.Error;
            InteractionLogger.Failure(PlainString.From("EnrichmentWorker.Attempt"), lastError, new { WorkerId = _workerId, ProjectId = projectId, Attempt = attempt });

            // Smart retries (transport plan §4.2): terminal transport signals stop retrying
            // immediately instead of burning the full backoff schedule on a doomed fetch —
            // 404/410, SSRF/security violations, exhausted WAF mints, and real 4xx statuses are
            // never auto-retriable; 429/5xx/transient requeue onto the non-blocking retry wheel.
            if (IsTerminalTransportError(lastError))
            {
                InteractionLogger.Mark(PlainString.From("EnrichmentWorker.TerminalSignal"), PlainString.From("S"),
                    new { projectId, attempt, code = lastError.Code.Value });
                return new(false, lastError, Terminal: true);
            }

            if (attempt < RetryDelays.Length)
            {
                if (_scheduleRetry is not null)
                {
                    var retryAtUtc = UtcInstant.From(_clock.GetUtcNow().Add(RetryDelays[attempt - 1]));
                    if (_scheduleRetry(projectId, PositiveInt.From(PlainInt.From(attempt + 1)), retryAtUtc).Value)
                    {
                        InteractionLogger.Mark(PlainString.From("EnrichmentWorker.RetryDeferred"), PlainString.From("D"),
                            new { projectId, attempt, nextAttempt = attempt + 1, retryAtUtc });
                        return new(false, lastError, DeferredToRetryWheel: true);
                    }
                }

                // Wheel full or no scheduler wired: release slot and keep backlog row retryable.
                return new(false, lastError, Terminal: false);
            }

            var exhausted = EnrichErrors.MaxAttemptsExhausted(
                projectId,
                PositiveInt.From(PlainInt.From(RetryDelays.Length)),
                lastError);
            InteractionLogger.Failure(PlainString.From("EnrichmentWorker.MaxAttemptsExhausted"), exhausted, new { WorkerId = _workerId.Value, ProjectId = projectId });
            return new(false, exhausted, Terminal: true);
        }

        // The detail page is the authoritative title, and for a project rehydrated from the
        // persisted backlog it is the *first* title this process ever sees - so the worker card
        // stops showing `#id` as soon as enrichment succeeds.
        _status.UpdateWorkerProjectTitle(_workerId, projectId, details.Title.Primitive);

        try
        {
            InteractionLogger.Mark(PlainString.From("EnrichmentWorker.UpsertStart"), PlainString.From("D"), new { projectId });
            // Medallion path (ADR-0023): atomic Bronze+Silver commit when a
            // coordinator is wired; it falls back to the legacy sequence for
            // sources without a Bronze binding.
            var upsertResult = _medallionCoordinator is not null
                ? await _medallionCoordinator.CommitDetailsAsync(details, cancellationToken).ConfigureAwait(false)
                : await CommitDetailsLegacyAsync(details, projectId, cancellationToken).ConfigureAwait(false);
            if (upsertResult.IsError.Value)
            {
                InteractionLogger.Failure(PlainString.From("EnrichmentWorker.UpsertFailed"), upsertResult.Error, new { projectId });
                return new(false, upsertResult.Error);
            }
            InteractionLogger.Mark(PlainString.From("EnrichmentWorker.UpsertSuccess"), PlainString.From("D"), new { projectId });

            // The parser's required-field contract can reject a reachable page
            // (EnrichmentStatus.Failed): UpsertDetailsAsync stores that status honestly but
            // clears the diagnostic columns, so stamp the terminal error here — same
            // DetailsIncomplete semantics the admin commit path applies.
            if (details.EnrichmentStatus == EnrichmentStatus.Failed)
            {
                var marked = await _projectRepository.MarkEnrichmentFailedAsync(
                    projectId,
                    EnrichErrors.DetailsIncomplete(projectId),
                    FailureDisposition.Terminal,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (marked.IsError.Value)
                {
                    InteractionLogger.Failure(PlainString.From("EnrichmentWorker.MarkEnrichmentFailed"), marked.Error, new { projectId });
                }
            }


        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report(PlainString.From("EnrichmentWorker.UpsertException"), ex, new { projectId });
            return new(false, EnrichErrors.Unexpected(projectId, ex));
        }

        try
        {
            var notification = await _notificationDispatcher.NotifyNewProjectsAsync(
                new List<ProjectSummary> { ToSummary(details) },
                cancellationToken).ConfigureAwait(false);
            if (notification.IsError.Value)
            {
                EngineCrashReporter.Report(
                    PlainString.From("EnrichmentWorker.NotificationError"),
                    new InvalidOperationException($"Notification dispatch failed: {notification.Error.Code}"),
                    new { projectId });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The data commit is already durable; notification failure must not restore backlog work.
            EngineCrashReporter.Report(PlainString.From("EnrichmentWorker.NotificationException"), ex, new { projectId });
        }

        return new(true);
    }

    /// <summary>
    /// True when <paramref name="error"/> carries a transport signal that must never be retried
    /// on this rung: missing resources, security violations, exhausted WAF mints, and genuine
    /// HTTP 4xx statuses. Non-transport failures (parse, persistence, unknown) stay retryable —
    /// <see cref="HttpFailurePolicy.ClassifyTransport"/> maps them to
    /// <see cref="TransportSignalKind.ClientError4xx"/> only when no status exists, so the 4xx arm
    /// additionally requires an explicit <see cref="DomainError.HttpStatusCode"/> to avoid
    /// misclassifying domain failures as terminal HTTP errors.
    /// </summary>
    private static bool IsTerminalTransportError(DomainError error)
    {
        if (error.Code.Value is "TR-004" or "TR-005" or "TR-008")
        {
            return true;
        }

        var assessment = HttpFailurePolicy.ClassifyTransport(error);
        return assessment.Signal.IsTerminal().Value
            || (assessment.Signal == TransportSignalKind.ClientError4xx
                && error.HttpStatusCode is not null);
    }

    private static Models.ProjectSummary ToSummary(ProjectDetails details)
    {
        return new()
        {
            Source = details.Source,
            ProjectId = details.ProjectId,
            Title = details.Title,
            Url = details.Url,
            Description = details.Description,
            ClientName = details.Owner?.Name ?? PlainString.Empty,
            ProposalCount = details.ProposalCount,
            ProjectStatus = details.ProjectStatus,
            Budget = details.Budget,
            DeliveryDays = details.DeliveryDays,
            DiscoveredAt = details.DiscoveredAt != default ? details.DiscoveredAt : UtcTimestamp.From(UtcInstant.Now()),
            // The moment enrichment actually completed (stamped by DetailParser), not this
            // notification's dispatch time - this is what the feed's ORDER BY sorts on, so a
            // project only moves to the top once its enrichment has genuinely finished.
            EnrichedAt = details.EnrichedAt,
        };
    }
}
