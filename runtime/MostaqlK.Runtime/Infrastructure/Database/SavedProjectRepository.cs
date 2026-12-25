using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// SQLite implementation of <see cref="ISavedProjectRepository"/> over the
/// <c>saved_projects</c> table (schema v13). All writes stamp <c>saved_at</c> with
/// <see cref="CanonicalTimestamp.FormatUtc"/> — never SQLite <c>datetime('now')</c>.
/// </summary>
public sealed class SavedProjectRepository : ISavedProjectRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;

    public SavedProjectRepository(SqliteConnectionFactory connectionFactory, SourceRegistry registry)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlySet<SourceProjectId>>> GetSavedIdsAsync(SourceId? source = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = source is not null
                ? "SELECT source_id, site_project_id FROM saved_projects WHERE source_id = @source_id;"
                : "SELECT source_id, site_project_id FROM saved_projects;";
            var rows = await connection.QueryAsync<SavedIdRow>(
                new CommandDefinition(sql, new { source_id = source?.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var ids = new HashSet<SourceProjectId>();
            foreach (var row in rows)
            {
                if (SiteProjectId.TryFrom(PlainLong.From(row.site_project_id), out var siteId))
                {
                    ids.Add(new SourceProjectId(SourceId.From(PlainString.From(row.source_id)), siteId));
                }
            }

            return Result<IReadOnlySet<SourceProjectId>>.Ok(ids);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlySet<SourceProjectId>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetSavedIdsAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> GetSavedSummariesAsync(SourceId? source = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = $"""
                SELECT p.project_id, p.source_id, p.title, p.url, p.client_name, p.client_meta,
                       p.publish_time_number, p.publish_time_text,
                       p.proposal_count, p.proposal_count_text,
                       p.description, p.budget, p.delivery_days,
                       {ProjectReadStateSql.IsUnreadColumn}, p.enrichment_status, p.discovered_at, p.project_status,
                       COALESCE((SELECT group_concat(name, ', ') FROM project_skills s WHERE s.project_id = p.project_id), '') AS skills_text,
                       p.enriched_at
                FROM saved_projects sp
                INNER JOIN projects p
                  ON p.source_id = sp.source_id AND p.site_project_id = sp.site_project_id
                {ProjectReadStateSql.Join}
                WHERE (@source_id IS NULL OR sp.source_id = @source_id)
                ORDER BY sp.saved_at DESC;
                """;
            var rows = await connection.QueryAsync<RowMaps.ProjectSummaryRow>(
                new CommandDefinition(sql, new { source_id = source?.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var results = new List<ProjectSummary>();
            foreach (var row in rows)
            {
                results.Add(row.ToSummary(_registry));
            }

            return Result<IReadOnlyList<ProjectSummary>>.Ok(results);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetSavedSummariesAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> SetSavedAsync(SourceProjectId projectId, PlainBool isSaved, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = isSaved.Value
                ? """
                    INSERT INTO saved_projects (source_id, site_project_id, saved_at)
                    VALUES (@source_id, @site_project_id, @saved_at)
                    ON CONFLICT(source_id, site_project_id) DO UPDATE SET saved_at = excluded.saved_at;
                    """
                : "DELETE FROM saved_projects WHERE source_id = @source_id AND site_project_id = @site_project_id;";
            await connection.ExecuteAsync(
                new CommandDefinition(sql, new
                {
                    source_id = projectId.Source.ToString(),
                    site_project_id = projectId.ProjectId.Primitive.Value,
                    saved_at = CanonicalTimestamp.FormatUtc(UtcInstant.Now()),
                }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(SetSavedAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> CountSavedAsync(SourceId? source = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = """
                SELECT COUNT(*)
                FROM saved_projects sp
                INNER JOIN projects p
                  ON p.source_id = sp.source_id AND p.site_project_id = sp.site_project_id
                WHERE (@source_id IS NULL OR sp.source_id = @source_id);
                """;
            var count = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(sql, new { source_id = source?.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(count)));
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(CountSavedAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> ClearAllSavedAsync(SourceId? source = null, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = source is { }
                ? "DELETE FROM saved_projects WHERE source_id = @source_id;"
                : "DELETE FROM saved_projects;";
            await connection.ExecuteAsync(
                new CommandDefinition(sql, new { source_id = source?.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(ClearAllSavedAsync)), ex));
        }
    }

    private sealed class SavedIdRow
    {
        public string source_id { get; set; } = string.Empty;
        public long site_project_id { get; set; }
    }
}
