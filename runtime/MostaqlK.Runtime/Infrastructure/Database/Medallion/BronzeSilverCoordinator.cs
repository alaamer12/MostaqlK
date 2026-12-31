using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Medallion;

/// <summary>
/// Atomic Bronze → Silver commit coordinator (ADR-0023). Every ingestion write
/// path (worker, poll service, admin store) funnels through here so the
/// source-owned Bronze upsert and the canonical Silver projection commit in a
/// single SQLite transaction — a crash can never leave Silver ahead of Bronze
/// or vice versa. Sources without a registered medallion binding keep the
/// legacy direct-to-Silver path.
/// </summary>
public sealed class BronzeSilverCoordinator
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly IProjectRepository _projects;
    private readonly IOwnerRepository _owners;
    private readonly IProjectBidderRepository _bidders;
    private readonly IReadOnlyDictionary<SourceId, SourceMedallionBinding> _bindings;
    private readonly TimeProvider _timeProvider;

    /// <summary>Per-source Bronze store + pure projector pair.</summary>
    public sealed record SourceMedallionBinding(
        ISourceBronzeStore Store,
        ISourceToCanonicalProjector Projector);

    public BronzeSilverCoordinator(
        SqliteConnectionFactory connectionFactory,
        IProjectRepository projects,
        IOwnerRepository owners,
        IProjectBidderRepository bidders,
        IEnumerable<SourceMedallionBinding> bindings,
        TimeProvider? timeProvider = null)
    {
        _connectionFactory = connectionFactory;
        _projects = projects;
        _owners = owners;
        _bidders = bidders;
        _bindings = bindings.ToDictionary(b => b.Store.Source);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private UtcTimestamp NowUtc() => UtcTimestamp.From(UtcInstant.From(_timeProvider.GetUtcNow()));

    /// <summary>True when the source has a Bronze store + projector registered.</summary>
    public bool IsMedallionSource(SourceId source) => _bindings.ContainsKey(source);

    /// <summary>
    /// Resolves the Bronze binding for callers that manage their own transaction
    /// (e.g. <c>AdminIngestionStore</c>) and need the store inside an existing
    /// <see cref="DbWriteContext"/>.
    /// </summary>
    public bool TryGetBinding(SourceId source, out SourceMedallionBinding binding) =>
        _bindings.TryGetValue(source, out binding!);

    /// <summary>
    /// Commits a discovery summary: Bronze upsert + Silver summary insert in one
    /// transaction. Returns the Silver result; when no binding exists the legacy
    /// direct write is used.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze/Silver summary commit failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> CommitSummaryAsync(
        ProjectSummary summary,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(summary.Source, out var binding))
        {
            return await _projects.InsertSummaryAsync(summary, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    var bronzeResult = await binding.Store.UpsertSummaryAsync(summary, context, ct)
                        .ConfigureAwait(false);
                    if (bronzeResult.IsError.Value)
                    {
                        if (context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return bronzeResult;
                    }

                    var silverResult = await _projects.InsertSummaryAsync(
                        summary, ProjectSummaryWritePolicy.InsertIfMissing, context, ct)
                        .ConfigureAwait(false);
                    if (silverResult.IsError.Value && context.Transaction is not null)
                    {
                        await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                    }

                    return silverResult;
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(CommitSummaryAsync)), ex));
        }
    }

    /// <summary>
    /// Commits a page of discovery summaries inside a single <c>BEGIN IMMEDIATE</c>
    /// transaction (Bronze upsert + Silver summary insert). Returns the count of
    /// newly inserted Silver rows.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze/Silver summary batch commit failure surfaced as Result.Err")]
    public Task<Result<NonNegativeInt>> CommitSummaryBatchAsync(
        IReadOnlyList<ProjectSummary> summaries,
        CancellationToken cancellationToken = default) =>
        CommitSummaryBatchAsync(summaries, addToBacklog: false, cancellationToken);

    /// <summary>
    /// Commits a page of discovery summaries (and optional persistent backlog rows when
    /// <paramref name="addToBacklog"/> is <see langword="true"/>) inside a single
    /// <c>BEGIN IMMEDIATE</c> transaction. Returns the count of newly inserted Silver rows.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze/Silver summary batch commit failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> CommitSummaryBatchAsync(
        IReadOnlyList<ProjectSummary> summaries,
        bool addToBacklog,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        if (summaries.Count == 0)
        {
            return Result<NonNegativeInt>.Ok(NonNegativeInt.Zero);
        }

        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    int inserted = 0;
                    foreach (ProjectSummary summary in summaries)
                    {
                        ct.ThrowIfCancellationRequested();

                        if (addToBacklog && _projects is ProjectRepository projectRepository)
                        {
                            var backlogResult = await projectRepository.AddToBacklogInContextAsync(
                                new Core.Sources.SourceProjectId(summary.Source, summary.ProjectId),
                                context,
                                ct).ConfigureAwait(false);
                            if (backlogResult.IsError.Value)
                            {
                                if (context.Transaction is not null)
                                {
                                    await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                                }

                                return Result<NonNegativeInt>.Err(backlogResult.Error);
                            }
                        }

                        if (_bindings.TryGetValue(summary.Source, out var binding))
                        {
                            var bronzeResult = await binding.Store.UpsertSummaryAsync(summary, context, ct)
                                .ConfigureAwait(false);
                            if (bronzeResult.IsError.Value)
                            {
                                if (context.Transaction is not null)
                                {
                                    await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                                }

                                return Result<NonNegativeInt>.Err(bronzeResult.Error);
                            }
                        }

                        var silverResult = await _projects.InsertSummaryAsync(
                            summary, ProjectSummaryWritePolicy.InsertIfMissing, context, ct)
                            .ConfigureAwait(false);
                        if (silverResult.IsError.Value)
                        {
                            if (context.Transaction is not null)
                            {
                                await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                            }

                            return Result<NonNegativeInt>.Err(silverResult.Error);
                        }

                        if (silverResult.Value.Value)
                        {
                            inserted++;
                        }
                    }

                    return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(inserted)));
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(CommitSummaryBatchAsync)), ex));
        }
    }

    /// <summary>
    /// Commits an enriched detail: Bronze upsert + owner + Silver details +
    /// bidders in one transaction. <c>BronzeSyncedAtUtc</c> is stamped here so
    /// every medallion write carries its sync instant.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze/Silver details commit failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> CommitDetailsAsync(
        ProjectDetails details,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(details.Source, out var binding))
        {
            return await CommitDetailsLegacyAsync(details, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            details.BronzeSyncedAtUtc = NowUtc();

            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    var bronzeResult = await binding.Store.UpsertDetailsAsync(details, context, ct)
                        .ConfigureAwait(false);
                    if (bronzeResult.IsError.Value)
                    {
                        if (context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return bronzeResult;
                    }

                    if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
                    {
                        var ownerResult = await _owners.UpsertAsync(details.Owner, context, cancellationToken: ct)
                            .ConfigureAwait(false);
                        if (ownerResult.IsError.Value)
                        {
                            if (context.Transaction is not null)
                            {
                                await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                            }

                            return ownerResult;
                        }
                    }

                    var silverResult = await _projects.UpsertDetailsAsync(details, context, ct)
                        .ConfigureAwait(false);
                    if (silverResult.IsError.Value)
                    {
                        if (context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return silverResult;
                    }

                    // Reconcile bidder rows unconditionally on live enrichment commits so
                    // an explicitly empty bidder set removes stale prior rows.
                    var biddersResult = await _bidders.ReplaceForProjectAsync(
                        details.Source,
                        details.ProjectId,
                        details.Bidders,
                        context: context,
                        cancellationToken: ct).ConfigureAwait(false);
                    if (biddersResult.IsError.Value)
                    {
                        if (context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return Result<PlainBool>.Err(biddersResult.Error);
                    }

                    return silverResult;
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(CommitDetailsAsync)), ex));
        }
    }

    /// <summary>
    /// Offline re-projection (ADR-0023): buffers Bronze snapshots on a dedicated
    /// read connection and rewrites Silver deterministically on a separate write
    /// connection — no concurrent transactions on a streaming reader, no network,
    /// no enrichment. Used by the reproject CLI and post-migration backfill.
    /// Returns the number of Silver rows written (summaries + details).
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze/Silver reprojection failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> ReprojectSourceAsync(
        SourceId source,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(source, out var binding))
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.SchemaInvalid(
                PlainString.From($"no medallion binding for source '{source}'")));
        }

        try
        {
            // Separate read phase from write phase so write transactions never
            // share a connection with an active streaming Bronze reader.
            var snapshots = new List<BronzeProjectSnapshot>();
            using (var readConnection = _connectionFactory.CreateConnection())
            {
                await foreach (var snapshot in binding.Store.StreamAllAsync(readConnection, cancellationToken)
                    .ConfigureAwait(false))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    snapshots.Add(snapshot);
                }
            }

            var written = 0;
            var writeBarrier = _connectionFactory.GetWriteBarrier();
            foreach (var snapshot in snapshots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var projection = binding.Projector.Project(snapshot);

                if (projection.Details is { } details)
                {
                    details.BronzeSyncedAtUtc = NowUtc();
                    var snapshotResult = await writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
                    {
                        if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
                        {
                            var ownerResult = await _owners.UpsertAsync(details.Owner, context, cancellationToken: ct)
                                .ConfigureAwait(false);
                            if (ownerResult.IsError.Value)
                            {
                                if (context.Transaction is not null)
                                {
                                    await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                                }

                                return ownerResult;
                            }
                        }

                        var silverResult = await _projects.UpsertDetailsAsync(details, context, ct)
                            .ConfigureAwait(false);
                        if (silverResult.IsError.Value)
                        {
                            if (context.Transaction is not null)
                            {
                                await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                            }

                            return silverResult;
                        }

                        // Reconcile bidders only when the Bronze snapshot actually
                        // carries bidder rows (current Bronze schemas store no
                        // bidder table, so an unconditional clear would erase live
                        // Silver bidder observations during offline re-projection).
                        if (details.Bidders.Count > 0)
                        {
                            var biddersResult = await _bidders.ReplaceForProjectAsync(
                                details.Source,
                                details.ProjectId,
                                details.Bidders,
                                context: context,
                                cancellationToken: ct).ConfigureAwait(false);
                            if (biddersResult.IsError.Value)
                            {
                                if (context.Transaction is not null)
                                {
                                    await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                                }

                                return Result<PlainBool>.Err(biddersResult.Error);
                            }
                        }

                        return Result<PlainBool>.Ok(PlainBool.True);
                    }, cancellationToken).ConfigureAwait(false);

                    if (snapshotResult.IsError.Value)
                    {
                        return Result<NonNegativeInt>.Err(snapshotResult.Error);
                    }

                    written++;
                }
                else if (projection.Summary is { } summary)
                {
                    var snapshotResult = await writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
                    {
                        var silverResult = await _projects.InsertSummaryAsync(
                            summary, ProjectSummaryWritePolicy.UpsertMutableFields, context, ct)
                            .ConfigureAwait(false);
                        if (silverResult.IsError.Value && context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return silverResult;
                    }, cancellationToken).ConfigureAwait(false);

                    if (snapshotResult.IsError.Value)
                    {
                        return Result<NonNegativeInt>.Err(snapshotResult.Error);
                    }

                    written++;
                }
            }

            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(written)));
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(ReprojectSourceAsync)), ex));
        }
    }

    /// <summary>Re-projects every medallion-bound source; returns rows written.</summary>
    public async Task<Result<NonNegativeInt>> ReprojectAllAsync(CancellationToken cancellationToken = default)
    {
        var total = 0;
        foreach (var source in _bindings.Keys)
        {
            var result = await ReprojectSourceAsync(source, cancellationToken).ConfigureAwait(false);
            if (result.IsError.Value)
            {
                return result;
            }

            total += result.Value.Value;
        }

        return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(total)));
    }

    /// <summary>Legacy direct-to-Silver detail commit for non-medallion sources.</summary>
    private async Task<Result<PlainBool>> CommitDetailsLegacyAsync(
        ProjectDetails details,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
                    {
                        var ownerResult = await _owners.UpsertAsync(details.Owner, context, cancellationToken: ct)
                            .ConfigureAwait(false);
                        if (ownerResult.IsError.Value)
                        {
                            if (context.Transaction is not null)
                            {
                                await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                            }

                            return ownerResult;
                        }
                    }

                    var silverResult = await _projects.UpsertDetailsAsync(details, context, ct).ConfigureAwait(false);
                    if (silverResult.IsError.Value || details.Bidders.Count == 0)
                    {
                        if (silverResult.IsError.Value && context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return silverResult;
                    }

                    var biddersResult = await _bidders.ReplaceForProjectAsync(
                        details.Source,
                        details.ProjectId,
                        details.Bidders,
                        context: context,
                        cancellationToken: ct).ConfigureAwait(false);
                    if (biddersResult.IsError.Value)
                    {
                        if (context.Transaction is not null)
                        {
                            await context.Transaction.RollbackAsync(ct).ConfigureAwait(false);
                        }

                        return Result<PlainBool>.Err(biddersResult.Error);
                    }

                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(CommitDetailsAsync)), ex));
        }
    }
}
