using System.Globalization;
using System.Text.Json;
using DuckDB.NET.Data;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public sealed partial class DuckDbAnalyticsProjection
{
    private async Task<Result<ProjectionStatus>> RefreshIncrementalLocked(CancellationToken cancellationToken)
    {
        var previousStatus = await GetStatusLocked(cancellationToken).ConfigureAwait(false);
        var processedAny = false;
        var changedDates = new HashSet<DateTime>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = await _outbox.ReadPendingAsync(PositiveInt.From(PlainInt.From(AnalyticsLimits.ProjectionBatchSize)), cancellationToken).ConfigureAwait(false);
            if (batch.Events.Count == 0)
            {
                break;
            }

            using var sqlite = _sqliteFactory.CreateConnection();
            await ApplyChangeBatchAsync(batch, sqlite, changedDates, cancellationToken).ConfigureAwait(false);
            await _outbox.CompleteBatchAsync(batch, cancellationToken).ConfigureAwait(false);
            processedAny = true;
        }

        if (!processedAny && previousStatus.IsReady.Value && !await SupplementaryTablesOutOfSyncAsync(cancellationToken).ConfigureAwait(false))
        {
            return Result<ProjectionStatus>.Ok(previousStatus);
        }

        if (changedDates.Count > 0)
        {
            await RefreshRollupsForDatesLocked(changedDates, cancellationToken).ConfigureAwait(false);
        }

        var refreshedAt = DateTime.SpecifyKind(_timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Utc);
        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            await ProjectSupplementaryTablesAsync(sqlite, refreshedAt, cancellationToken).ConfigureAwait(false);
        }
        var sourceWatermark = await WriteDuckDbWatermarksAsync(refreshedAt).ConfigureAwait(false);
        var counts = await QueryRowsAsyncLocked("""
            SELECT CAST((SELECT COUNT(*) FROM projection_projects) AS BIGINT) AS projects,
                   CAST((SELECT COUNT(*) FROM analytics_observations) AS BIGINT) AS observations;
            """, [], 1).ConfigureAwait(false);
        await ExecuteNonQueryLocked("""
            UPDATE projection_meta SET
                last_success_utc = $now,
                last_source_watermark_utc = $watermark,
                projected_rows = $projects,
                observation_rows = $observations,
                last_error_code = NULL
            WHERE id = 1;
            """,
        [
            new(NonEmptyString.From(PlainString.From("$now")), refreshedAt),
            new(NonEmptyString.From(PlainString.From("$watermark")), sourceWatermark),
            new(NonEmptyString.From(PlainString.From("$projects")), counts[0].Long(K("projects")).Value),
            new(NonEmptyString.From(PlainString.From("$observations")), counts[0].Long(K("observations")).Value),
        ]).ConfigureAwait(false);

        return Result<ProjectionStatus>.Ok(await GetStatusLocked(cancellationToken).ConfigureAwait(false));
    }

    private async Task<bool> SupplementaryTablesOutOfSyncAsync(CancellationToken cancellationToken)
    {
        using var sqlite = _sqliteFactory.CreateConnection();
        return await TableCountDiffersAsync(sqlite, "lifecycle_events", "projection_lifecycle_events", cancellationToken).ConfigureAwait(false)
            || await TableCountDiffersAsync(sqlite, "performers", "projection_performers", cancellationToken).ConfigureAwait(false)
            || await TableCountDiffersAsync(sqlite, "project_bidders", "projection_bids", cancellationToken).ConfigureAwait(false)
            || await TableCountDiffersAsync(sqlite, "project_bidders", "projection_bidders", cancellationToken).ConfigureAwait(false)
            || await TableCountDiffersAsync(sqlite, "telemetry_events", "projection_telemetry", cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> TableCountDiffersAsync(
        SqliteConnection sqlite,
        string sqliteTable,
        string duckTable,
        CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, sqliteTable, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        using var sCmd = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        sCmd.CommandText = $"SELECT COUNT(*) FROM {sqliteTable};";
#pragma warning restore S2077
        var sqliteCount = Convert.ToInt64(await sCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

        using var dCmd = _connection!.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        dCmd.CommandText = $"SELECT COUNT(*) FROM {duckTable};";
#pragma warning restore S2077
        var duckCount = Convert.ToInt64(await dCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return sqliteCount != duckCount;
    }

    private async Task ApplyChangeBatchAsync(
        AnalyticsChangeBatch batch,
        SqliteConnection sqlite,
        ISet<DateTime> changedDates,
        CancellationToken cancellationToken)
    {
        var projectIds = new HashSet<long>();
        var snapshotIds = new HashSet<long>();
        var ownerIds = new HashSet<long>();
        var deletedProjectKeys = new HashSet<(string Source, string Key)>();
        var backlogChanged = false;

        foreach (var item in batch.Events)
        {
            switch (item.EventType.Value)
            {
                case "project_upsert":
                case "project_relations":
                    if (TryReadInt64(item.PayloadJson.Value, "project_id", out var projectId))
                    {
                        projectIds.Add(projectId);
                    }

                    break;
                case "project_deleted":
                    if (TryReadInt64(item.PayloadJson.Value, "project_id", out var deletedProjectId))
                    {
                        projectIds.Add(deletedProjectId);
                    }

                    if (TryParseProjectKey(item.AggregateKey.Primitive.Value, out var deletedSource, out var deletedKey))
                    {
                        deletedProjectKeys.Add((deletedSource, deletedKey));
                    }

                    break;
                case "snapshot_committed":
                    if (TryReadInt64(item.PayloadJson.Value, "snapshot_id", out var snapshotId))
                    {
                        snapshotIds.Add(snapshotId);
                    }

                    break;
                case "owner_upsert":
                    if (TryReadInt64(item.PayloadJson.Value, "owner_id", out var ownerId))
                    {
                        ownerIds.Add(ownerId);
                    }

                    break;
                case "backlog_changed":
                    backlogChanged = true;
                    break;
            }
        }

        if (snapshotIds.Count > 0 || projectIds.Count > 0)
        {
            await EnsureIncomingProjectsLocked().ConfigureAwait(false);
        }

        if (snapshotIds.Count > 0)
        {
            var snapshotFacts = await ReadSnapshotFactsAsync(sqlite, snapshotIds, _registry, cancellationToken).ConfigureAwait(false);
            if (snapshotFacts.Count > 0)
            {
                var write = await WriteProjectBatchLocked(snapshotFacts, cancellationToken).ConfigureAwait(false);
                foreach (var date in write.ObservedDates)
                {
                    changedDates.Add(date);
                }
            }
        }

        List<(ProjectionFact Fact, bool HasSnapshots)> currentFacts;
        if (projectIds.Count > 0)
        {
            currentFacts = await ReadCurrentFactsAsync(sqlite, projectIds, _registry, cancellationToken).ConfigureAwait(false);
            var fallbackFacts = currentFacts.Where(item => !item.HasSnapshots).Select(item => item.Fact).ToArray();
            if (fallbackFacts.Length > 0)
            {
                var write = await WriteProjectBatchLocked(fallbackFacts, cancellationToken).ConfigureAwait(false);
                foreach (var date in write.ObservedDates)
                {
                    changedDates.Add(date);
                }
            }

            var currentOnlyFacts = currentFacts.Where(item => item.HasSnapshots).Select(item => item.Fact).ToArray();
            if (currentOnlyFacts.Length > 0)
            {
                _ = await WriteProjectBatchLocked(currentOnlyFacts, cancellationToken, writeObservations: false).ConfigureAwait(false);
            }

            await RewriteProjectRelationsForProjectsAsync(sqlite, currentFacts.Select(item => item.Fact).ToArray(), cancellationToken).ConfigureAwait(false);
        }

        if (ownerIds.Count > 0)
        {
            await ProjectOwnersForIdsAsync(sqlite, ownerIds, cancellationToken).ConfigureAwait(false);
        }

        if (backlogChanged)
        {
            await ProjectBacklogAsync(sqlite, cancellationToken).ConfigureAwait(false);
        }

        if (deletedProjectKeys.Count > 0)
        {
            var deletedDates = await DeleteProjectsAsync(deletedProjectKeys, cancellationToken).ConfigureAwait(false);
            foreach (var date in deletedDates)
            {
                changedDates.Add(date);
            }
        }
    }

    private async Task EnsureIncomingProjectsLocked()
    {
        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_projects;
            DROP TABLE IF EXISTS seen_project_keys;
            CREATE TEMP TABLE incoming_projects AS
                SELECT *, CAST(NULL AS VARCHAR) AS event_id FROM projection_projects LIMIT 0;
            CREATE TEMP TABLE seen_project_keys (source_id VARCHAR, project_key VARCHAR, PRIMARY KEY(source_id, project_key));
            DELETE FROM incoming_projects;
            DELETE FROM seen_project_keys;
            """).ConfigureAwait(false);
    }

    private static async Task<List<(ProjectionFact Fact, bool HasSnapshots)>> ReadCurrentFactsAsync(
        SqliteConnection sqlite,
        IReadOnlySet<long> projectIds,
        SourceRegistry? registry,
        CancellationToken cancellationToken)
    {
        var parameters = new List<AnalyticsParameter>();
        var placeholders = new List<string>(projectIds.Count);
        foreach (var projectId in projectIds)
        {
            var name = "$project" + placeholders.Count;
            placeholders.Add(name);
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From(name)), projectId));
        }

        using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        command.CommandText = $"""
            SELECT {CurrentProjectionColumns},
                   NULL, COALESCE(p.enriched_at, p.discovered_at), NULL, p.project_id,
                   CASE WHEN EXISTS (SELECT 1 FROM project_snapshots s WHERE s.project_id = p.project_id) THEN 1 ELSE 0 END
            FROM projects p
            {ReadStateJoin}
            WHERE p.project_id IN ({string.Join(',', placeholders)})
            ORDER BY p.project_id;
            """;
#pragma warning restore S2077
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name.Value, parameter.Value ?? DBNull.Value);
        }

        var facts = new List<(ProjectionFact, bool)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            facts.Add((ProjectionFactMapper.MapCurrent(reader, registry), !(await reader.IsDBNullAsync(40, cancellationToken).ConfigureAwait(false)) && reader.GetInt64(40) != 0));
        }

        return facts;
    }

    private static async Task<List<ProjectionFact>> ReadSnapshotFactsAsync(
        SqliteConnection sqlite,
        IReadOnlySet<long> snapshotIds,
        SourceRegistry? registry,
        CancellationToken cancellationToken)
    {
        var parameters = new List<AnalyticalParameterValue>();
        var placeholders = new List<string>(snapshotIds.Count);
        foreach (var snapshotId in snapshotIds)
        {
            var name = "$snapshot" + placeholders.Count;
            placeholders.Add(name);
            parameters.Add(new AnalyticalParameterValue(name, snapshotId));
        }

        using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        command.CommandText = $"""
            SELECT {SnapshotProjectionColumns},
                   NULL, NULL, NULL, NULL,
                   'snapshot:' || CAST(s.snapshot_id AS TEXT), s.observed_at_utc, s.content_hash,
                   s.snapshot_id,
                   s.budget_shape, s.budget_currency_iso, s.budget_billing_unit, s.budget_quality_status
            FROM project_snapshots s
            JOIN projects p ON p.project_id = s.project_id
            {ReadStateJoin}
            WHERE s.snapshot_id IN ({string.Join(',', placeholders)})
            ORDER BY s.snapshot_id;
            """;
#pragma warning restore S2077
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        var facts = new List<ProjectionFact>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            facts.Add(ProjectionFactMapper.MapSnapshot(reader, registry));
        }

        return facts;
    }

    private async Task RewriteProjectRelationsForProjectsAsync(
        SqliteConnection sqlite,
        IReadOnlyList<ProjectionFact> projects,
        CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return;
        }

        var parameters = new List<AnalyticsParameter>();
        var conditions = new List<string>(projects.Count);
        for (var index = 0; index < projects.Count; index++)
        {
            var sourceName = "$source" + index;
            var keyName = "$key" + index;
            conditions.Add($"(source_id = {sourceName} AND project_key = {keyName})");
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From(sourceName)), projects[index].SourceId));
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From(keyName)), projects[index].ProjectKey));
        }

        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked($"""
            DELETE FROM projection_project_skills WHERE {string.Join(" OR ", conditions)};
            DELETE FROM projection_assets WHERE {string.Join(" OR ", conditions)};
            """, parameters, transaction).ConfigureAwait(false);

        var projectIds = projects.Select(project => project.InternalProjectId).ToArray();
        var sqliteParameters = new List<string>(projectIds.Length);
        using (var command = sqlite.CreateCommand())
        {
            for (var index = 0; index < projectIds.Length; index++)
            {
                var name = "$project" + index;
                sqliteParameters.Add(name);
                command.Parameters.AddWithValue(name, projectIds[index].Primitive.Value);
            }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
            command.CommandText = $"""
                SELECT p.source_id, p.source_id || ':' || CAST(p.site_project_id AS TEXT), s.name
                FROM projects p JOIN project_skills s ON s.project_id = p.project_id
                WHERE p.project_id IN ({string.Join(',', sqliteParameters)})
                ORDER BY p.project_id, s.name;
                """;
#pragma warning restore S2077
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            using var appender = _connection.CreateAppender("projection_project_skills");
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                appender.AppendRow((reader.GetString(0), reader.GetString(1), reader.GetString(2)), static (row, state) =>
                {
                    var (source, key, skill) = state;
                    row.AppendValue(source).AppendValue(key).AppendValue(ProjectionFactMapper.Bounded(PlainString.From(skill), PlainInt.From(256))?.Value);
                });
            }
        }

        using (var command = sqlite.CreateCommand())
        {
            for (var index = 0; index < projectIds.Length; index++)
            {
                command.Parameters.AddWithValue("$project" + index, projectIds[index].Primitive.Value);
            }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
            command.CommandText = $"""
                SELECT p.source_id, p.source_id || ':' || CAST(p.site_project_id AS TEXT),
                       a.asset_id, a.extension, a.size_bytes, a.requires_auth
                FROM projects p JOIN assets a ON a.project_id = p.project_id
                WHERE p.project_id IN ({string.Join(',', sqliteParameters)});
                """;
#pragma warning restore S2077
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            using var appender = _connection.CreateAppender("projection_assets");
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                appender.AppendRow(reader, static (row, value) =>
                {
                    row.AppendValue(value.GetString(0))
                        .AppendValue(value.GetString(1))
                        .AppendValue(value.GetInt64(2))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(3) ? (PlainString?)null : PlainString.From(value.GetString(3)), PlainInt.From(32))?.Value)
                        .AppendValue(value.IsDBNull(4) ? (long?)null : value.GetInt64(4))
                        .AppendValue(!value.IsDBNull(5) && value.GetInt64(5) != 0);
                });
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectOwnersForIdsAsync(
        SqliteConnection sqlite,
        IReadOnlySet<long> ownerIds,
        CancellationToken cancellationToken)
    {
        var placeholders = new List<string>(ownerIds.Count);
        using var command = sqlite.CreateCommand();
        foreach (var ownerId in ownerIds)
        {
            var name = "$owner" + placeholders.Count;
            placeholders.Add(name);
            command.Parameters.AddWithValue(name, ownerId);
        }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        command.CommandText = $"""
            SELECT source_id, owner_id, rating, completed_projects_count, hiring_rate_percent,
                   registered_at, open_projects_count, in_progress_projects_count,
                   ongoing_communications_count, last_seen_at
            FROM owners
            WHERE owner_id IN ({string.Join(',', placeholders)})
            ORDER BY owner_id;
            """;
#pragma warning restore S2077

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_owners;
            CREATE TEMP TABLE incoming_owners AS SELECT * FROM projection_owners LIMIT 0;
            """).ConfigureAwait(false);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_owners"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                appender.AppendRow(reader, static (row, value) =>
                {
                    var source = value.GetString(0);
                    var ownerId = value.GetInt64(1);
                    row.AppendValue(source)
                        .AppendValue(CanonicalEntityKey.OwnerKey(NonEmptyString.From(PlainString.From(source)), OwnerId.From(PlainLong.From(ownerId))).Primitive.Value)
                        .AppendValue(ownerId)
                        .AppendValue(value.IsDBNull(2) ? (double?)null : value.GetDouble(2))
                        .AppendValue(value.IsDBNull(3) ? (int?)null : value.GetInt32(3))
                        .AppendValue(value.IsDBNull(4) ? (double?)null : value.GetDouble(4))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)), PlainInt.From(128))?.Value)
                        .AppendValue(value.IsDBNull(6) ? (int?)null : value.GetInt32(6))
                        .AppendValue(value.IsDBNull(7) ? (int?)null : value.GetInt32(7))
                        .AppendValue(value.IsDBNull(8) ? (int?)null : value.GetInt32(8))
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(9) ? null : PlainString.From(value.GetString(9)))?.Value.UtcDateTime);
                });
            }
        }

        await ExecuteNonQueryLocked("""
            INSERT INTO projection_owners SELECT * FROM incoming_owners
            ON CONFLICT(source_id, owner_key) DO UPDATE SET
                owner_id = excluded.owner_id,
                rating = excluded.rating,
                completed_projects_count = excluded.completed_projects_count,
                hiring_rate_percent = excluded.hiring_rate_percent,
                registered_at = excluded.registered_at,
                open_projects_count = excluded.open_projects_count,
                in_progress_projects_count = excluded.in_progress_projects_count,
                ongoing_communications_count = excluded.ongoing_communications_count,
                last_seen_at = excluded.last_seen_at;
            """, transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyCollection<DateTime>> DeleteProjectsAsync(
        IReadOnlySet<(string Source, string Key)> projectKeys,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parameters = new List<AnalyticsParameter>();
        var conditions = new List<string>(projectKeys.Count);
        foreach (var (source, key) in projectKeys)
        {
            var index = conditions.Count;
            var sourceName = "$source" + index;
            var keyName = "$key" + index;
            conditions.Add($"(source_id = {sourceName} AND project_key = {keyName})");
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From(sourceName)), source));
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From(keyName)), key));
        }

        var conditionSql = string.Join(" OR ", conditions);
        var dates = await QueryRowsAsyncLocked($"""
            SELECT DISTINCT CAST(observed_at AS DATE) AS observed_date
            FROM projection_observations
            WHERE {conditionSql};
            """, parameters, 5_000).ConfigureAwait(false);
        await ExecuteNonQueryLocked($"""
            DELETE FROM projection_projects WHERE {conditionSql};
            DELETE FROM projection_observations WHERE {conditionSql};
            DELETE FROM projection_project_skills WHERE {conditionSql};
            DELETE FROM projection_assets WHERE {conditionSql};
            """, parameters).ConfigureAwait(false);
        return dates.Select(row => row.NullableUtcDateTime(K("observed_date"))?.Primitive.Value.UtcDateTime ?? throw new InvalidDataException("A deleted observation has an invalid date."))
            .ToArray();
    }

    private async Task RefreshRollupsForDatesLocked(
        IReadOnlySet<DateTime> dates,
        CancellationToken cancellationToken)
    {
        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS changed_rollup_dates;
            CREATE TEMP TABLE changed_rollup_dates AS SELECT CAST(NULL AS DATE) AS observed_date LIMIT 0;
            """).ConfigureAwait(false);
        using (var appender = _connection!.CreateAppender("changed_rollup_dates"))
        {
            foreach (var date in dates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(date, static (row, value) => row.AppendValue(value));
            }
        }

        await ExecuteNonQueryLocked("""
            DELETE FROM analytics_daily_rollup
            WHERE observed_date IN (SELECT observed_date FROM changed_rollup_dates);
            INSERT INTO analytics_daily_rollup
            SELECT source_id,
                   CAST(observed_at AS DATE) AS observed_date,
                   CAST(COUNT(*) AS BIGINT) AS observation_count,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS project_count,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS median_proposals,
                   CAST(MEDIAN(budget_mid) FILTER (WHERE budget_shape IN ('exact', 'range')) AS DOUBLE) AS median_budget_mid
            FROM analytics_observations
            WHERE CAST(observed_at AS DATE) IN (SELECT observed_date FROM changed_rollup_dates)
            GROUP BY source_id, CAST(observed_at AS DATE);
            """).ConfigureAwait(false);
    }

    private static bool TryReadInt64(string json, string propertyName, out long value)
    {
        value = 0;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(propertyName, out var property)
                || !property.TryGetInt64(out value))
            {
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseProjectKey(string aggregateKey, out string source, out string key)
    {
        source = string.Empty;
        key = string.Empty;
        var separator = aggregateKey.LastIndexOf(':');
        if (separator <= 0 || separator == aggregateKey.Length - 1)
        {
            return false;
        }

        source = aggregateKey[..separator];
        key = aggregateKey;
        return true;
    }

    private sealed record AnalyticalParameterValue(string Name, long Value);
}
