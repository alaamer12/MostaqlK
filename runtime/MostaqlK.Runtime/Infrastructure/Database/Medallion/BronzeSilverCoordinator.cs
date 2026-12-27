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

    /// <summary>Per-source Bronze store + pure projector pair.</summary>
    public sealed record SourceMedallionBinding(
        ISourceBronzeStore Store,
        ISourceToCanonicalProjector Projector);

    public BronzeSilverCoordinator(
        SqliteConnectionFactory connectionFactory,
        IProjectRepository projects,
        IOwnerRepository owners,
        IProjectBidderRepository bidders,
        IEnumerable<SourceMedallionBinding> bindings)
    {
        _connectionFactory = connectionFactory;
        _projects = projects;
        _owners = owners;
        _bidders = bidders;
        _bindings = bindings.ToDictionary(b => b.Store.Source);
    }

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
    public async Task<Result<PlainBool>> CommitSummaryAsync(
        ProjectSummary summary,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(summary.Source, out var binding))
        {
            return await _projects.InsertSummaryAsync(summary, cancellationToken).ConfigureAwait(false);
        }

        using var connection = _connectionFactory.CreateConnection();
        using var transaction = (SqliteTransaction)await connection
            .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var context = new DbWriteContext(connection, transaction);

        var bronzeResult = await binding.Store.UpsertSummaryAsync(summary, context, cancellationToken)
            .ConfigureAwait(false);
        if (bronzeResult.IsError.Value)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return bronzeResult;
        }

        var silverResult = await _projects.InsertSummaryAsync(
            summary, ProjectSummaryWritePolicy.InsertIfMissing, context, cancellationToken)
            .ConfigureAwait(false);
        if (silverResult.IsError.Value)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return silverResult;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return silverResult;
    }

    /// <summary>
    /// Commits an enriched detail: Bronze upsert + owner + Silver details +
    /// bidders in one transaction. <c>BronzeSyncedAtUtc</c> is stamped here so
    /// every medallion write carries its sync instant.
    /// </summary>
    public async Task<Result<PlainBool>> CommitDetailsAsync(
        ProjectDetails details,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(details.Source, out var binding))
        {
            return await CommitDetailsLegacyAsync(details, cancellationToken).ConfigureAwait(false);
        }

        details.BronzeSyncedAtUtc = UtcTimestamp.Now();

        using var connection = _connectionFactory.CreateConnection();
        using var transaction = (SqliteTransaction)await connection
            .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var context = new DbWriteContext(connection, transaction);

        var bronzeResult = await binding.Store.UpsertDetailsAsync(details, context, cancellationToken)
            .ConfigureAwait(false);
        if (bronzeResult.IsError.Value)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return bronzeResult;
        }

        if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
        {
            var ownerResult = await _owners.UpsertAsync(details.Owner, context, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (ownerResult.IsError.Value)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return ownerResult;
            }
        }

        var silverResult = await _projects.UpsertDetailsAsync(details, context, cancellationToken)
            .ConfigureAwait(false);
        if (silverResult.IsError.Value)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return silverResult;
        }

        if (details.Bidders.Count > 0)
        {
            var biddersResult = await _bidders.ReplaceForProjectAsync(
                details.Source,
                details.ProjectId,
                details.Bidders,
                context: context,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (biddersResult.IsError.Value)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<PlainBool>.Err(biddersResult.Error);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return silverResult;
    }

    /// <summary>
    /// Offline re-projection (ADR-0023): streams every Bronze snapshot for
    /// <paramref name="source"/> and rewrites Silver deterministically — no
    /// network, no enrichment. Used by the reproject CLI and post-migration
    /// backfill. Returns the number of Silver details rows written.
    /// </summary>
    public async Task<Result<NonNegativeInt>> ReprojectSourceAsync(
        SourceId source,
        CancellationToken cancellationToken = default)
    {
        if (!_bindings.TryGetValue(source, out var binding))
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.SchemaInvalid(
                PlainString.From($"no medallion binding for source '{source}'")));
        }

        var written = 0;
        using var connection = _connectionFactory.CreateConnection();
        await foreach (var snapshot in binding.Store.StreamAllAsync(connection, cancellationToken)
            .ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projection = binding.Projector.Project(snapshot);
            if (projection.Details is not { } details)
            {
                continue;
            }

            details.BronzeSyncedAtUtc = UtcTimestamp.Now();
            using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var context = new DbWriteContext(connection, transaction);

            if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
            {
                var ownerResult = await _owners.UpsertAsync(details.Owner, context, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (ownerResult.IsError.Value)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return Result<NonNegativeInt>.Err(ownerResult.Error);
                }
            }

            var silverResult = await _projects.UpsertDetailsAsync(details, context, cancellationToken)
                .ConfigureAwait(false);
            if (silverResult.IsError.Value)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<NonNegativeInt>.Err(silverResult.Error);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            written++;
        }

        return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(written)));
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
        if (details.Owner.Name.Length > 0 || details.Owner.OwnerId != default)
        {
            var ownerResult = await _owners.UpsertAsync(details.Owner, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (ownerResult.IsError.Value)
            {
                return ownerResult;
            }
        }

        var silverResult = await _projects.UpsertDetailsAsync(details, cancellationToken).ConfigureAwait(false);
        if (silverResult.IsError.Value || details.Bidders.Count == 0)
        {
            return silverResult;
        }

        var biddersResult = await _bidders.ReplaceForProjectAsync(
            details.Source,
            details.ProjectId,
            details.Bidders,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return biddersResult.IsError.Value
            ? Result<PlainBool>.Err(biddersResult.Error)
            : Result<PlainBool>.Ok(PlainBool.True);
    }
}
