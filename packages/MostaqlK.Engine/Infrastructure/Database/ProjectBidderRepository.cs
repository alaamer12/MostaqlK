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
        SourceId source, long siteProjectId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT source_id, site_project_id, performer_key, display_name,
                       bid_amount, delivered_days, state, bid_text
                FROM project_bidders
                WHERE source_id = @source AND site_project_id = @project
                ORDER BY rowid;
                """;
            var rows = await connection.QueryAsync<BidderRow>(new CommandDefinition(
                sql, new { source = source.ToString(), project = siteProjectId }, cancellationToken: cancellationToken));
            return Result<IReadOnlyList<ProjectBidder>>.Ok(
                [.. rows.Select(r => r.ToBidder())]);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectBidder>>.Err(DatabaseErrors.QueryFailed(nameof(GetForProjectAsync), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Replace failure surfaced as Result.Err")]
    public Task<Result<int>> ReplaceForProjectAsync(
        SourceId source, long siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        CancellationToken cancellationToken) =>
        ReplaceForProjectAsync(source, siteProjectId, bidders, observedAtUtc: null, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Replace failure surfaced as Result.Err")]
    public async Task<Result<int>> ReplaceForProjectAsync(
        SourceId source, long siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        DateTimeOffset? observedAtUtc = null, DbWriteContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using SqliteConnection? ownedConnection = context is null ? _connectionFactory.CreateConnection() : null;
            using SqliteTransaction? ownedTransaction = ownedConnection?.BeginTransaction();
            SqliteConnection connection = context?.Connection ?? ownedConnection!;
            SqliteTransaction? tx = context?.Transaction ?? ownedTransaction;

            // One transaction, one source, one project. The DELETE is scoped by BOTH, so re-crawling
            // project X on one source can never clear project X's rows on another, and an empty set is
            // stored as "this crawl found no offers" rather than silently keeping the old ones.
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM project_bidders WHERE source_id = @source AND site_project_id = @project;",
                new { source = source.ToString(), project = siteProjectId },
                transaction: tx, cancellationToken: cancellationToken));

            string seenAt = CanonicalTimestamp.FormatUtc(observedAtUtc ?? TimeProvider.System.GetUtcNow());
            const string insert = """
                INSERT INTO project_bidders (source_id, site_project_id, performer_key, display_name, bid_amount, delivered_days, state, bid_text, seen_at)
                VALUES (@source, @project, @key, @name, @amount, @days, @state, @text, @seen_at)
                ON CONFLICT(source_id, site_project_id, performer_key) DO UPDATE SET
                    display_name = excluded.display_name,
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
                    project = siteProjectId,
                    key = b.PerformerKey,
                    name = (string?)b.DisplayName,
                    amount = (double?)b.BidAmount,
                    days = (int?)b.DeliveredDays,
                    state = (string?)b.State,
                    text = (string?)b.BidText,
                    seen_at = seenAt,
                }, transaction: tx, cancellationToken: cancellationToken));
            }

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }

            return Result<int>.Ok(bidders.Count);
        }
        catch (SqliteException ex)
        {
            return Result<int>.Err(DatabaseErrors.QueryFailed(nameof(ReplaceForProjectAsync), ex));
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
            SiteProjectId = site_project_id,
            PerformerKey = performer_key,
            DisplayName = display_name,
            BidAmount = bid_amount,
            DeliveredDays = delivered_days,
            State = state,
            BidText = bid_text,
        };
    }
}
