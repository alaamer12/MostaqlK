using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Read-side store for Platform API v1: queries the immutable <c>api_enriched_feed</c> keyset
/// joined to <c>projects</c> (and <c>project_skills</c> for taxonomy), plus the
/// <c>/sources</c> and <c>/categories</c> projections. All SQL is parameterized; the only
/// interpolated fragments come from <see cref="HermeticFilterParser"/>'s allowlisted templates.
/// </summary>
public sealed class PlatformFeedStore(SqliteConnectionFactory connectionFactory)
{
    /// <summary>Page-size bounds (contract §7): default 25, hard max 100.</summary>
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    /// <summary>
    /// One row of the enriched feed joined to its project. <see cref="Seq"/> is the immutable
    /// keyset cursor; <see cref="InternalProjectId"/> feeds the Crockford wire id.
    /// </summary>
    public sealed record FeedRow(
        long Seq,
        long InternalProjectId,
        string SourceId,
        long SiteProjectId,
        string Title,
        string? Url,
        string? Description,
        string? ClientName,
        string? ProjectStatus,
        string? ProjectType,
        string? RenewalPeriod,
        int? DeliveryDays,
        string? ExecutorName,
        int? ProposalCount,
        string? ProposalCountText,
        string? Budget,
        string? FirstEnrichedAtUtc,
        string? DiscoveredAtUtc,
        string? EnrichedAtUtc,
        string? BudgetMin,
        string? BudgetMax);

    /// <summary>
    /// Fetches up to <paramref name="pageSize"/> feed rows with <c>seq &gt; afterSeq</c>,
    /// applying the compiled hermetic filter. Fetches one extra row internally is the caller's
    /// job — this returns exactly what matched, ordered by <c>seq ASC</c>.
    /// </summary>
    public async Task<IReadOnlyList<FeedRow>> QueryFeedAsync(
        string whereSql,
        IReadOnlyList<(string Name, object Value)> parameters,
        long afterSeq,
        int pageSize,
        CancellationToken cancellationToken)
    {
        // The hermetic WHERE always includes the keyset bound so a pageToken can never skip
        // the seq window; the compiled filter fragment is parameterized SQL only.
        var bound = string.IsNullOrEmpty(whereSql)
            ? "WHERE f.seq > $afterSeq"
            : $"{whereSql} AND f.seq > $afterSeq";
        var sql = $$"""
            SELECT f.seq, p.project_id, p.source_id, p.site_project_id, p.title, p.url,
                   p.description, p.client_name, p.project_status, p.project_type,
                   p.renewal_period, p.delivery_days, p.executor_name,
                   p.proposal_count, p.proposal_count_text, p.budget,
                   f.first_enriched_at_utc, p.discovered_at, p.enriched_at,
                   f.budget_min, f.budget_max
            FROM api_enriched_feed f
            JOIN projects p ON p.project_id = f.project_id
            {{bound}}
            ORDER BY f.seq ASC
            LIMIT $limit;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
#pragma warning disable S2077 // WHERE fragment is compiled by HermeticFilterParser from an allowlisted template set — clause shape only, all values parameterized.
        command.CommandText = sql;
#pragma warning restore S2077
        command.Parameters.AddWithValue("$afterSeq", afterSeq);
        command.Parameters.AddWithValue("$limit", pageSize + 1);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<FeedRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(await ReadFeedRowAsync(reader, cancellationToken).ConfigureAwait(false));
        }

        return rows;
    }

    /// <summary>
    /// Per-saved-query feed: hits attributed to <paramref name="queryId"/> joined through
    /// <c>projects</c> into the immutable enriched feed, keyset-ordered by <c>f.seq</c> exactly
    /// like <see cref="QueryFeedAsync"/>. Hits are unique per (query, project) so no row can
    /// duplicate; projects not yet enriched simply do not appear until they reach the feed.
    /// </summary>
    public async Task<IReadOnlyList<FeedRow>> QuerySavedQueryFeedAsync(
        string queryId,
        long afterSeq,
        int pageSize,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT f.seq, p.project_id, p.source_id, p.site_project_id, p.title, p.url,
                   p.description, p.client_name, p.project_status, p.project_type,
                   p.renewal_period, p.delivery_days, p.executor_name,
                   p.proposal_count, p.proposal_count_text, p.budget,
                   f.first_enriched_at_utc, p.discovered_at, p.enriched_at,
                   f.budget_min, f.budget_max
            FROM api_project_query_hits h
            JOIN projects p ON p.source_id = h.source_id AND p.site_project_id = h.site_project_id
            JOIN api_enriched_feed f ON f.project_id = p.project_id
            WHERE h.query_id = $queryId AND f.seq > $afterSeq
            ORDER BY f.seq ASC
            LIMIT $limit;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$queryId", queryId);
        command.Parameters.AddWithValue("$afterSeq", afterSeq);
        command.Parameters.AddWithValue("$limit", pageSize + 1);

        var rows = new List<FeedRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(await ReadFeedRowAsync(reader, cancellationToken).ConfigureAwait(false));
        }

        return rows;
    }

    /// <summary>Fetches one feed row by internal project id (null when absent from the feed).</summary>
    public async Task<FeedRow?> GetFeedRowAsync(long internalProjectId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT f.seq, p.project_id, p.source_id, p.site_project_id, p.title, p.url,
                   p.description, p.client_name, p.project_status, p.project_type,
                   p.renewal_period, p.delivery_days, p.executor_name,
                   p.proposal_count, p.proposal_count_text, p.budget,
                   f.first_enriched_at_utc, p.discovered_at, p.enriched_at,
                   f.budget_min, f.budget_max
            FROM api_enriched_feed f
            JOIN projects p ON p.project_id = f.project_id
            WHERE p.project_id = $projectId;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$projectId", internalProjectId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await ReadFeedRowAsync(reader, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Maps one joined feed row; ordinals 0-4 are NOT NULL, 5-20 nullable.</summary>
    private static async Task<FeedRow> ReadFeedRowAsync(SqliteDataReader reader, CancellationToken cancellationToken)
    {
        static async Task<string?> ReadStringOrNullAsync(
            SqliteDataReader r, int ordinal, CancellationToken ct) =>
            await r.IsDBNullAsync(ordinal, ct).ConfigureAwait(false) ? null : r.GetString(ordinal);

        static async Task<int?> ReadInt32OrNullAsync(
            SqliteDataReader r, int ordinal, CancellationToken ct) =>
            await r.IsDBNullAsync(ordinal, ct).ConfigureAwait(false) ? null : r.GetInt32(ordinal);

        return new FeedRow(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetString(2),
            reader.GetInt64(3),
            reader.GetString(4),
            await ReadStringOrNullAsync(reader, 5, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 6, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 7, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 8, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 9, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 10, cancellationToken).ConfigureAwait(false),
            await ReadInt32OrNullAsync(reader, 11, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 12, cancellationToken).ConfigureAwait(false),
            await ReadInt32OrNullAsync(reader, 13, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 14, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 15, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 16, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 17, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 18, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 19, cancellationToken).ConfigureAwait(false),
            await ReadStringOrNullAsync(reader, 20, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Skill names for a project, ordered — feeds <c>skills</c>/<c>categorySlug</c>.</summary>
    public async Task<IReadOnlyList<string>> GetProjectSkillsAsync(long internalProjectId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT name FROM project_skills WHERE project_id = $projectId ORDER BY name;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$projectId", internalProjectId);
        var skills = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            skills.Add(reader.GetString(0));
        }

        return skills;
    }

    /// <summary>One persisted attribute value row (v15 schema: raw + normalized).</summary>
    public sealed record AttributeRow(
        string Key, string Section, int Ordinal, string ValueKind,
        string? RawValue, string? NormalizedValue, string? Unit);

    /// <summary>
    /// Lossless attributes of a project, ordered by key then ordinal (ADR-0022).
    /// </summary>
    public async Task<IReadOnlyList<AttributeRow>> GetProjectAttributesAsync(long internalProjectId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT attribute_key, section, ordinal, value_kind, raw_value, normalized_value, unit
            FROM project_attributes
            WHERE project_id = $projectId
            ORDER BY attribute_key, ordinal;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$projectId", internalProjectId);
        var rows = new List<AttributeRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(ReadAttributeRow(reader));
        }

        return rows;
    }

    /// <summary>
    /// Lossless attributes of a project's owner, resolved through
    /// <c>projects.owner_id</c> + <c>projects.source_id</c> (site owner id), ordered by key.
    /// </summary>
    public async Task<IReadOnlyList<AttributeRow>> GetOwnerAttributesAsync(long internalProjectId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT a.attribute_key, a.section, a.ordinal, a.value_kind, a.raw_value, a.normalized_value, a.unit
            FROM owner_attributes a
            JOIN projects p ON p.owner_id = a.owner_id AND p.source_id = a.source_id
            WHERE p.project_id = $projectId
            ORDER BY a.attribute_key, a.ordinal;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$projectId", internalProjectId);
        var rows = new List<AttributeRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(ReadAttributeRow(reader));
        }

        return rows;
    }

    private static AttributeRow ReadAttributeRow(SqliteDataReader reader)
    {
        static string? ReadStringOrNull(SqliteDataReader r, int ordinal) =>
            r.IsDBNull(ordinal) ? null : r.GetString(ordinal);

        return new AttributeRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            ReadStringOrNull(reader, 4),
            ReadStringOrNull(reader, 5),
            ReadStringOrNull(reader, 6));
    }

    /// <summary>Distinct source ids present in the feed — the consumer-visible source list.</summary>
    public async Task<IReadOnlyList<string>> ListFeedSourceIdsAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT DISTINCT p.source_id
            FROM api_enriched_feed f
            JOIN projects p ON p.project_id = f.project_id
            ORDER BY p.source_id;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var ids = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>Distinct skill names present in the feed — the subscription vocabulary /skills serves.</summary>
    public async Task<IReadOnlyList<string>> ListFeedSkillNamesAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT DISTINCT s.name
            FROM project_skills s
            JOIN api_enriched_feed f ON f.project_id = s.project_id
            ORDER BY s.name;
            """;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var slugs = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            slugs.Add(reader.GetString(0));
        }

        return slugs;
    }
}
