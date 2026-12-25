using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Utilities;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.SearchIndex;

/// <summary>
/// Queries the SQLite FTS5 virtual table (see <c>FtsSchema.sql</c>) for bilingual
/// (Arabic/English) full-text project search, used by the advanced search feature.
/// Search is scoped to one source: rows are returned with composite identity resolved
/// exactly like the other repository reads (band-subtracted site ids + <c>Source</c>).
/// </summary>
public sealed class FtsQueryService
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;

    public FtsQueryService(SqliteConnectionFactory connectionFactory, SourceRegistry registry)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
    }

    /// <summary>
    /// Hard page bound for FTS results. The raw <c>MATCH</c> set was UNBOUNDED before the v3
    /// read-model wave (the LIMIT audit, plan Step 1): a common word could pull every matching row
    /// across the join. Rank order keeps the most relevant rows; the feed shows at most a page.
    /// </summary>
    public const int MaxSearchResults = 50;

    /// <summary>One page of cross-source FTS results with total/has-more metadata for load-more.</summary>
    public sealed record FtsSearchPage(IReadOnlyList<ProjectSummary> Items, NonNegativeInt Total, PlainBool HasMore);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> SearchAsync(SourceId source, PlainString query, PositiveInt? limit = null, CancellationToken cancellationToken = default)
    {
        if (query.IsNullOrWhiteSpace)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Ok(new List<ProjectSummary>());
        }

        // Clamp the caller's bound: the page limit is a hard contract, not a suggestion.
        int effectiveLimit = Math.Clamp(limit?.Value ?? MaxSearchResults, 1, MaxSearchResults);

        try
        {
            // Professional search: support prefix matching for each term.
            // Transforms "تصمي" to "تصمي*" and "تصميم موقع" to "تصميم* موقع*".
            var enhancedQuery = BuildMatchQuery(query);
            if (enhancedQuery.Length == 0)
            {
                return Result<IReadOnlyList<ProjectSummary>>.Ok(new List<ProjectSummary>());
            }

            using var connection = _connectionFactory.CreateConnection();
            var sql = $"""
                SELECT p.project_id, p.source_id, p.title, p.url, p.client_name, p.client_meta,
                       p.publish_time_number, p.publish_time_text,
                       p.proposal_count, p.proposal_count_text,
                       {ProjectReadStateSql.IsUnreadColumn}, p.enrichment_status, p.discovered_at, p.description, p.budget, p.delivery_days,
                       p.project_status,
                       COALESCE((SELECT group_concat(name, ', ') FROM project_skills s WHERE s.project_id = p.project_id), '') AS skills_text
                FROM projects_fts f
                JOIN projects p ON p.project_id = f.project_id
                {ProjectReadStateSql.Join}
                WHERE f.projects_fts MATCH @query AND p.source_id = @source_id
                ORDER BY rank
                LIMIT @limit;
                """;

            var results = new List<ProjectSummary>();
            var rows = await connection.QueryAsync<RowMaps.FtsProjectSummaryRow>(
                new CommandDefinition(sql, new { query = enhancedQuery, source_id = source.ToString(), limit = effectiveLimit }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var row in rows)
            {
                results.Add(row.ToFtsSummary(_registry));
            }

            return Result<IReadOnlyList<ProjectSummary>>.Ok(results);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(SearchAsync)), ex));
        }
    }

    /// <summary>
    /// Cross-source overload: <paramref name="source"/> null searches every source; otherwise
    /// scoped identically to <see cref="SearchAsync(SourceId, PlainString, PositiveInt?, CancellationToken)"/>.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<FtsSearchPage>> SearchAsync(SourceId? source, PlainString query, PositiveInt? limit = null, NonNegativeInt? offset = null, CancellationToken cancellationToken = default)
    {
        if (query.IsNullOrWhiteSpace)
        {
            return Result<FtsSearchPage>.Ok(new FtsSearchPage(Array.Empty<ProjectSummary>(), NonNegativeInt.From(PlainInt.From(0)), PlainBool.False));
        }

        int effectiveLimit = Math.Clamp(limit?.Value ?? MaxSearchResults, 1, MaxSearchResults);
        int effectiveOffset = Math.Max(0, offset?.Value ?? 0);

        try
        {
            var enhancedQuery = BuildMatchQuery(query);
            if (enhancedQuery.Length == 0)
            {
                return Result<FtsSearchPage>.Ok(new FtsSearchPage(Array.Empty<ProjectSummary>(), NonNegativeInt.From(PlainInt.From(0)), PlainBool.False));
            }

            using var connection = _connectionFactory.CreateConnection();
            var sql = $"""
                SELECT p.project_id, p.source_id, p.title, p.url, p.client_name, p.client_meta,
                       p.publish_time_number, p.publish_time_text,
                       p.proposal_count, p.proposal_count_text,
                       {ProjectReadStateSql.IsUnreadColumn}, p.enrichment_status, p.discovered_at, p.description, p.budget, p.delivery_days,
                       p.project_status,
                       COALESCE((SELECT group_concat(name, ', ') FROM project_skills s WHERE s.project_id = p.project_id), '') AS skills_text
                FROM projects_fts f
                JOIN projects p ON p.project_id = f.project_id
                {ProjectReadStateSql.Join}
                WHERE f.projects_fts MATCH @query AND (@source_id IS NULL OR p.source_id = @source_id)
                ORDER BY rank
                LIMIT @limit OFFSET @offset;
                """;
            const string countSql = """
                SELECT COUNT(*)
                FROM projects_fts f
                JOIN projects p ON p.project_id = f.project_id
                WHERE f.projects_fts MATCH @query AND (@source_id IS NULL OR p.source_id = @source_id);
                """;

            var parameters = new { query = enhancedQuery, source_id = source?.ToString(), limit = effectiveLimit, offset = effectiveOffset };
            var rows = await connection.QueryAsync<RowMaps.FtsProjectSummaryRow>(
                new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);
            var total = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var results = rows.Select(row => row.ToFtsSummary(_registry)).ToList();
            return Result<FtsSearchPage>.Ok(new FtsSearchPage(
                results,
                NonNegativeInt.From(PlainInt.From(total)),
                PlainBool.From(total > effectiveOffset + results.Count)));
        }
        catch (SqliteException ex)
        {
            return Result<FtsSearchPage>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(SearchAsync)), ex));
        }
    }

    /// <summary>
    /// Builds the FTS5 MATCH expression: each whitespace-separated term is stripped of Arabic
    /// diacritics (mirroring the <c>fts_normalize</c> SQL function applied at index-write time —
    /// unicode61's remove_diacritics does not cover Arabic harakat), quote-escaped, and turned
    /// into a prefix token.
    /// </summary>
    private static string BuildMatchQuery(PlainString query)
    {
        var terms = query.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => StringNormalization.StripDiacritics(PlainString.From(t)).Value.Trim())
            .Where(t => t.Length > 0)
            .Select(t => $"\"{t.Replace("\"", "\"\"")}\"*");
        return string.Join(" ", terms);
    }
}
