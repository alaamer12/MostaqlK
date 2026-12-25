using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IProjectBidderRepository"/>
public sealed class ProjectBidderRepository : IProjectBidderRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ProjectBidderRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectBidder>>> GetForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT b.source_id, b.site_project_id, b.performer_key, pf.display_name,
                       b.bid_amount, b.delivered_days, b.state, b.bid_text
                FROM project_bidders b
                LEFT JOIN performers pf
                  ON pf.source_id = b.source_id AND pf.performer_key = b.performer_key
                WHERE b.source_id = @source AND b.site_project_id = @project
                ORDER BY b.rowid;
                """;
            var rows = await connection.QueryAsync<BidderRow>(new CommandDefinition(
                sql, new { source = source.ToString(), project = siteProjectId.Primitive.Value }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<IReadOnlyList<ProjectBidder>>.Ok(
                [.. rows.Select(r => r.ToBidder())]);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectBidder>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetForProjectAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Replace failure surfaced as Result.Err")]
    public Task<Result<NonNegativeInt>> ReplaceForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        CancellationToken cancellationToken) =>
        ReplaceForProjectAsync(source, siteProjectId, bidders, observedAtUtc: null, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Replace failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> ReplaceForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        UtcTimestamp? observedAtUtc = null, DbWriteContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using SqliteConnection? ownedConnection = context is null ? _connectionFactory.CreateConnection() : null;
            using SqliteTransaction? ownedTransaction = ownedConnection is null
                ? null
                : (SqliteTransaction?)await ownedConnection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            SqliteConnection connection = context?.Connection ?? ownedConnection!;
            SqliteTransaction? tx = context?.Transaction ?? ownedTransaction;

            // One transaction, one source, one project. The DELETE is scoped by BOTH, so re-crawling
            // project X on one source can never clear project X's rows on another, and an empty set is
            // stored as "this crawl found no offers" rather than silently keeping the old ones.
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM project_bidders WHERE source_id = @source AND site_project_id = @project;",
                new { source = source.ToString(), project = siteProjectId.Primitive.Value },
                transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);

            string seenAt = CanonicalTimestamp.FormatUtc(observedAtUtc?.Primitive ?? UtcInstant.Now());
            // v14 3NF: display_name lives only on performers. Every bidder's performer row
            // must exist for the project_bidders FK, so upsert performers first inside the
            // same transaction — preferring a non-empty incoming name, never erasing a known one.
            const string upsertPerformer = """
                INSERT INTO performers (source_id, performer_key, display_name, last_seen_at)
                VALUES (@source, @key, @name, @seen_at)
                ON CONFLICT(source_id, performer_key) DO UPDATE SET
                    display_name = COALESCE(excluded.display_name, performers.display_name),
                    last_seen_at = excluded.last_seen_at;
                """;
            foreach (ProjectBidder b in bidders)
            {
                await connection.ExecuteAsync(new CommandDefinition(upsertPerformer, new
                {
                    source = source.ToString(),
                    key = b.PerformerKey.ToString(),
                    name = b.DisplayName?.Value,
                    seen_at = seenAt,
                }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            const string insert = """
                INSERT INTO project_bidders (source_id, site_project_id, performer_key, bid_amount, delivered_days, state, bid_text, seen_at)
                VALUES (@source, @project, @key, @amount, @days, @state, @text, @seen_at)
                ON CONFLICT(source_id, site_project_id, performer_key) DO UPDATE SET
                    bid_amount = excluded.bid_amount,
                    delivered_days = excluded.delivered_days,
                    state = excluded.state,
                    bid_text = excluded.bid_text,
                    seen_at = excluded.seen_at;
                """;
            foreach (ProjectBidder b in bidders)
            {
                await connection.ExecuteAsync(new CommandDefinition(insert, new
                {
                    source = source.ToString(),
                    project = siteProjectId.Primitive.Value,
                    key = b.PerformerKey.ToString(),
                    amount = b.BidAmount is { } ba ? (double?)ba.Value : null,
                    days = b.DeliveredDays?.Primitive.Value,
                    state = b.State?.Value,
                    text = b.BidText?.Value,
                    seen_at = seenAt,
                }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(bidders.Count)));
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(ReplaceForProjectAsync)), ex));
        }
    }

    private sealed class BidderRow
    {
        public string source_id { get; set; } = string.Empty;
        public long site_project_id { get; set; }
        public string performer_key { get; set; } = string.Empty;
        public string? display_name { get; set; }
        public double? bid_amount { get; set; }
        public int? delivered_days { get; set; }
        public string? state { get; set; }
        public string? bid_text { get; set; }

        public ProjectBidder ToBidder() => new()
        {
            Source = SourceId.From(PlainString.From(source_id)),
            SiteProjectId = SiteProjectId.From(PlainLong.From(site_project_id)),
            PerformerKey = PerformerKey.From(PlainString.From(performer_key)),
            DisplayName = NonEmptyString.TryFrom(PlainString.From(display_name), out var dn) ? dn : null,
            BidAmount = bid_amount is { } ba && NonNegativeDecimal.TryFrom(PlainDecimal.From((decimal)ba), out var nnd) ? nnd : null,
            DeliveredDays = delivered_days is > 0 ? DurationDays.From(PlainInt.From(delivered_days.Value)) : null,
            State = NonEmptyString.TryFrom(PlainString.From(state), out var st) ? st : null,
            BidText = NonEmptyString.TryFrom(PlainString.From(bid_text), out var bt) ? bt : null,
        };
    }
}
