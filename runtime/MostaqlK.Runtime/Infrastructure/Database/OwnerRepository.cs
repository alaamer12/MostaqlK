using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IOwnerRepository"/>
public sealed class OwnerRepository : IOwnerRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;

    public OwnerRepository(SqliteConnectionFactory connectionFactory, SourceRegistry registry)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
    }

    private long InternalId(Owner owner) =>
        _registry.ToInternalProjectId(new SourceProjectId(owner.Source, SiteProjectId.From(owner.OwnerId.Primitive))).Primitive.Value;

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> UpsertAsync(Owner owner, CancellationToken cancellationToken = default) =>
        UpsertAsync(owner, context: null, observedAtUtc: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> UpsertAsync(
        Owner owner,
        DbWriteContext? context,
        UtcTimestamp? observedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (context is null)
            {
                return await _connectionFactory.GetWriteBarrier()
                    .ExecuteImmediateAsync(
                        (writeContext, ct) => UpsertAsync(owner, writeContext, observedAtUtc, ct),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            SqliteConnection connection = context.Value.Connection;
            using var command = connection.CreateCommand();
            command.Transaction = context.Value.Transaction;
            // Selective-update semantics: identity fields (name/profile/avatar) are only set
            // on first insert; on conflict only last_seen_at + stat columns are refreshed -
            // other owner fields are never overwritten.
            command.CommandText = """
                INSERT INTO owners
                    (owner_id, source_id, name, profile_url, avatar_url, rating, completed_projects_count,
                     hiring_rate_percent, registered_at, open_projects_count,
                     in_progress_projects_count, ongoing_communications_count, last_seen_at)
                VALUES
                    (@owner_id, @source_id, @name, @profile_url, @avatar_url, @rating, @completed_projects_count,
                     @hiring_rate_percent, @registered_at, @open_projects_count,
                     @in_progress_projects_count, @ongoing_communications_count, @last_seen_at)
                ON CONFLICT(source_id, owner_id) DO UPDATE SET
                    last_seen_at = excluded.last_seen_at,
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    hiring_rate_percent = excluded.hiring_rate_percent,
                    registered_at = excluded.registered_at,
                    open_projects_count = excluded.open_projects_count,
                    in_progress_projects_count = excluded.in_progress_projects_count,
                    ongoing_communications_count = excluded.ongoing_communications_count;
                """;
            command.Parameters.AddWithValue("@owner_id", InternalId(owner));
            command.Parameters.AddWithValue("@source_id", owner.Source.ToString());
            command.Parameters.AddWithValue("@name", owner.Name.Value);
            command.Parameters.AddWithValue("@profile_url", owner.ProfileUrl is null ? DBNull.Value : owner.ProfileUrl.Value.ToString());
            command.Parameters.AddWithValue("@avatar_url", owner.AvatarUrl is null ? DBNull.Value : owner.AvatarUrl.Value.ToString());
            command.Parameters.AddWithValue("@rating", owner.Rating is null ? DBNull.Value : owner.Rating.Value.Primitive.Value);
            command.Parameters.AddWithValue("@completed_projects_count", owner.CompletedProjectsCount is null ? DBNull.Value : owner.CompletedProjectsCount.Value.Value);
            command.Parameters.AddWithValue("@hiring_rate_percent", owner.HiringRatePercent is null ? DBNull.Value : (double)owner.HiringRatePercent.Value.Value);
            command.Parameters.AddWithValue("@registered_at", owner.RegisteredAt is null ? DBNull.Value : owner.RegisteredAt.Value.Value);
            command.Parameters.AddWithValue("@open_projects_count", owner.OpenProjectsCount is null ? DBNull.Value : owner.OpenProjectsCount.Value.Value);
            command.Parameters.AddWithValue("@in_progress_projects_count", owner.InProgressProjectsCount is null ? DBNull.Value : owner.InProgressProjectsCount.Value.Value);
            command.Parameters.AddWithValue("@ongoing_communications_count", owner.OngoingCommunicationsCount is null ? DBNull.Value : owner.OngoingCommunicationsCount.Value.Value);
            command.Parameters.AddWithValue("@last_seen_at", CanonicalTimestamp.FormatUtc(observedAtUtc?.Primitive ?? UtcInstant.Now()));

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(UpsertAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<NonNegativeInt>.Err")]
    public async Task<Result<NonNegativeInt>> DeleteByIdRangeAsync(SourceId source, OwnerId minOwnerId, OwnerId maxOwnerId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = "DELETE FROM owners WHERE source_id = @source AND owner_id BETWEEN @min_id AND @max_id;";
                    command.Parameters.AddWithValue("@source", source.ToString());
                    command.Parameters.AddWithValue("@min_id", _registry.ToInternalProjectId(new SourceProjectId(source, SiteProjectId.From(minOwnerId.Primitive))).Primitive.Value);
                    command.Parameters.AddWithValue("@max_id", _registry.ToInternalProjectId(new SourceProjectId(source, SiteProjectId.From(maxOwnerId.Primitive))).Primitive.Value);

                    var rowsAffected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(Math.Max(0, rowsAffected))));
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(DeleteByIdRangeAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<Owner>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT owner_id, source_id, name, profile_url, avatar_url, rating, completed_projects_count, hiring_rate_percent,
                       registered_at, open_projects_count, in_progress_projects_count, ongoing_communications_count
                FROM owners;
                """;

            var results = new List<Owner>();
            var rows = await connection.QueryAsync<RowMaps.OwnerRow>(
                new CommandDefinition(sql, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var row in rows)
            {
                results.Add(row.ToOwner(_registry));
            }

            return Result<IReadOnlyList<Owner>>.Ok(results);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<Owner>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetAllAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<Owner?>> GetByIdAsync(SourceId source, OwnerId ownerId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT owner_id, source_id, name, profile_url, avatar_url, rating, completed_projects_count, hiring_rate_percent,
                       registered_at, open_projects_count, in_progress_projects_count, ongoing_communications_count
                FROM owners
                WHERE source_id = @source_id AND owner_id = @owner_id
                LIMIT 1;
                """;

            var internalOwnerId = _registry.ToInternalProjectId(
                new SourceProjectId(source, SiteProjectId.From(ownerId.Primitive))).Primitive.Value;
            var row = await connection.QueryFirstOrDefaultAsync<RowMaps.OwnerRow>(
                new CommandDefinition(sql, new { source_id = source.ToString(), owner_id = internalOwnerId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<Owner?>.Ok(row?.ToOwner(_registry));
        }
        catch (SqliteException ex)
        {
            return Result<Owner?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetByIdAsync)), ex));
        }
    }
}
