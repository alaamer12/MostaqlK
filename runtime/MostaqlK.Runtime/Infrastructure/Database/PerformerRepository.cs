using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IPerformerRepository"/>
public sealed class PerformerRepository : IPerformerRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public PerformerRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Upsert failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> UpsertAsync(Performer performer, CancellationToken cancellationToken = default) =>
        UpsertAsync(performer, PerformerUpsertPolicy.PreserveDisplayName, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Upsert failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> UpsertAsync(
        Performer performer,
        PerformerUpsertPolicy policy,
        DbWriteContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using SqliteConnection? ownedConnection = context is null ? _connectionFactory.CreateConnection() : null;
            SqliteConnection connection = context?.Connection ?? ownedConnection!;
            SqliteTransaction? transaction = context?.Transaction;

            // Selective-update like owners: identity (display name / profile / avatar) set on first
            // insert; on conflict PreserveDisplayName refreshes only stats + last_seen, while
            // PreferIncomingDisplayName prefers non-null incoming identity values. The composite key
            // scopes the conflict to this source, so a rival id that collides across sites is two
            // rows, not one overwriting the other (§1 I2; 0003's "band disjointness is not the only guard" rule).
            const string preserveSql = """
                INSERT INTO performers
                    (source_id, performer_key, display_name, profile_url, avatar_url,
                     rating, completed_projects_count, completion_rate, live_presence, last_seen_at)
                VALUES
                    (@source, @key, @name, @profile, @avatar,
                     @rating, @completed, @completion, @presence, @seen)
                ON CONFLICT(source_id, performer_key) DO UPDATE SET
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    completion_rate = excluded.completion_rate,
                    live_presence = excluded.live_presence,
                    last_seen_at = excluded.last_seen_at;
                """;
            const string preferIncomingSql = """
                INSERT INTO performers
                    (source_id, performer_key, display_name, profile_url, avatar_url,
                     rating, completed_projects_count, completion_rate, live_presence, last_seen_at)
                VALUES
                    (@source, @key, @name, @profile, @avatar,
                     @rating, @completed, @completion, @presence, @seen)
                ON CONFLICT(source_id, performer_key) DO UPDATE SET
                    display_name = COALESCE(excluded.display_name, performers.display_name),
                    profile_url = COALESCE(excluded.profile_url, performers.profile_url),
                    avatar_url = COALESCE(excluded.avatar_url, performers.avatar_url),
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    completion_rate = excluded.completion_rate,
                    live_presence = excluded.live_presence,
                    last_seen_at = excluded.last_seen_at;
                """;

            string sql = policy switch
            {
                PerformerUpsertPolicy.PreserveDisplayName => preserveSql,
                PerformerUpsertPolicy.PreferIncomingDisplayName => preferIncomingSql,
                _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, null),
            };

            await connection.ExecuteAsync(new CommandDefinition(sql, new
            {
                source = performer.Source.ToString(),
                key = performer.PerformerKey.ToString(),
                name = performer.DisplayName.Value,
                profile = performer.ProfileUrl?.ToString(),
                avatar = performer.AvatarUrl?.ToString(),
                rating = performer.Rating?.Primitive.Value,
                completed = performer.CompletedProjectsCount?.Value,
                completion = performer.CompletionRate is { } cr ? (double?)cr.Value : null,
                presence = performer.LivePresence?.Value,
                seen = CanonicalTimestamp.FormatUtc(performer.LastSeenAt.Primitive),
            }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(UpsertAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<Performer?>> GetByKeyAsync(SourceId source, PerformerKey performerKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT source_id, performer_key, display_name, profile_url, avatar_url,
                       rating, completed_projects_count, completion_rate, live_presence, last_seen_at
                FROM performers
                WHERE source_id = @source AND performer_key = @key;
                """;
            var row = await connection.QueryFirstOrDefaultAsync<PerformerRow>(
                new CommandDefinition(sql, new { source = source.ToString(), key = performerKey.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<Performer?>.Ok(row?.ToPerformer());
        }
        catch (SqliteException ex)
        {
            return Result<Performer?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetByKeyAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<Performer>>> ListBySourceAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT source_id, performer_key, display_name, profile_url, avatar_url,
                       rating, completed_projects_count, completion_rate, live_presence, last_seen_at
                FROM performers
                WHERE source_id = @source;
                """;
            var rows = await connection.QueryAsync<PerformerRow>(
                new CommandDefinition(sql, new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<IReadOnlyList<Performer>>.Ok(rows.Select(r => r.ToPerformer()).ToList());
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<Performer>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(ListBySourceAsync)), ex));
        }
    }

    private sealed class PerformerRow
    {
        public string source_id { get; set; } = string.Empty;
        public string performer_key { get; set; } = string.Empty;
        public string? display_name { get; set; }
        public string? profile_url { get; set; }
        public string? avatar_url { get; set; }
        public double? rating { get; set; }
        public int? completed_projects_count { get; set; }
        public double? completion_rate { get; set; }
        public string? live_presence { get; set; }
        public string? last_seen_at { get; set; }

        public Performer ToPerformer() => new()
        {
            Source = SourceId.From(PlainString.From(source_id)),
            PerformerKey = PerformerKey.From(PlainString.From(performer_key)),
            DisplayName = PlainString.From(display_name),
            ProfileUrl = HttpUrl.TryFrom(PlainString.From(profile_url), out var pu) ? pu : null,
            AvatarUrl = HttpUrl.TryFrom(PlainString.From(avatar_url), out var au) ? au : null,
            Rating = rating is { } r && RatingScore.TryFrom(PlainDouble.From(r), out var rs) ? rs : null,
            CompletedProjectsCount = completed_projects_count is >= 0 ? NonNegativeInt.From(PlainInt.From(completed_projects_count.Value)) : null,
            CompletionRate = completion_rate is { } cr && PercentageDecimal.TryFrom(PlainDecimal.From((decimal)cr), out var pc) ? pc : null,
            LivePresence = NonEmptyString.TryFrom(PlainString.From(live_presence), out var lp) ? lp : null,
            LastSeenAt = UtcTimestamp.From(CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(last_seen_at), UtcInstant.Now())),
        };
    }
}
