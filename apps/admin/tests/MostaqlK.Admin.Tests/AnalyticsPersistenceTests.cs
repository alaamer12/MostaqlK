using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.TestSupport.Generators;
using MostaqlK.TestSupport.Seeding;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class AnalyticsPersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mostaqlk-analytics-persistence-" + Guid.NewGuid().ToString("N"));

    public AnalyticsPersistenceTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task Legacy_outbox_is_migrated_without_data_loss_and_backfilled_for_incremental_projection()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        await DowngradeOutboxShapeAsync(factory);

        var registry = new SourceRegistry([MostaqlSource.Instance]);
        var projectId = registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(701)))).Primitive.Value;
        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"""
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, description, budget, delivery_days,
                     project_status, client_name, enrichment_status, discovered_at, enriched_at)
                VALUES
                    ($id, 'mostaql', 701, 'Legacy migration synthetic', '{InertUrlGenerator.SiteProject(701)}',
                     'Legacy description', '150', 7, 'Open', 'Synthetic owner', 'Enriched',
                     '2026-11-28T10:00:00Z', '2026-11-28T10:01:00Z');
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }

        await new SnapshotSeeder(factory).SeedAsync(new SnapshotSeed(
            SourceId.Mostaql,
            701,
            projectId,
            new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero),
            "legacy-snapshot",
            "legacy-test"));

        await AdminSchemaInstaller.InstallAsync(factory);

        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM ingestion_outbox WHERE event_id = 'legacy-event';"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM ingestion_outbox WHERE event_id = 'snapshot:1';"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM ingestion_outbox WHERE event_id = 'backfill:project:' || $id;",
            ("$id", projectId)), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Legacy migration synthetic", await ScalarAsync(factory,
            "SELECT title FROM project_snapshots WHERE source_id = 'mostaql' AND site_project_id = 701;"));

        var projection = new DuckDbAnalyticsProjection(
            factory,
            options,
            new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))),
            new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))));
        using (projection)
        {
            var refreshed = await projection.RefreshAsync();
            Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);
            Assert.Equal(1L, refreshed.Value.ProjectedProjects.Value);
            Assert.Equal(1L, refreshed.Value.ProjectedObservations.Value);
        }

        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM ingestion_outbox WHERE processed_at IS NULL;"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(factory,
            """
            SELECT COUNT(*) FROM projection_watermarks
            WHERE source_id = 'mostaql' AND last_sequence = source_sequence AND source_sequence > 0;
            """), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Snapshot_and_outbox_writes_roll_back_together()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        var registry = new SourceRegistry([MostaqlSource.Instance]);
        var projectId = registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(702)))).Primitive.Value;
        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"""
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, budget, delivery_days,
                     project_status, client_name, enrichment_status, discovered_at, enriched_at)
                VALUES
                    ($id, 'mostaql', 702, 'Transactional synthetic', '{InertUrlGenerator.SiteProject(702)}',
                     '150', 7, 'Open', 'Synthetic owner', 'Enriched', '2026-11-28T10:00:00Z', '2026-11-28T10:01:00Z');
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }

        var before = await ScalarAsync(factory, "SELECT COUNT(*) FROM ingestion_outbox;");
        using (var sqlite = factory.CreateConnection())
        {
            using var transaction = sqlite.BeginTransaction();
            using var command = sqlite.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO project_snapshots
                    (source_id, site_project_id, project_id, observed_at_utc, content_hash,
                     enrichment_status, auth_mode, fencing_token)
                VALUES
                    ('mostaql', 702, $id, '2026-11-28T10:01:00Z', 'rolled-back',
                     'Enriched', 'anonymous', 'transaction-test');
                INSERT INTO project_snapshots
                    (source_id, site_project_id, project_id, observed_at_utc, content_hash,
                     enrichment_status, auth_mode, fencing_token)
                VALUES
                    ('mostaql', 702, $id, '2026-11-28T10:01:00Z', 'rolled-back',
                     'Enriched', 'anonymous', 'transaction-test');
                """;
            command.Parameters.AddWithValue("$id", projectId);
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
            transaction.Rollback();
        }

        Assert.Equal(Convert.ToInt64(before, System.Globalization.CultureInfo.InvariantCulture), Convert.ToInt64(await ScalarAsync(factory, "SELECT COUNT(*) FROM ingestion_outbox;"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM project_snapshots WHERE content_hash = 'rolled-back';"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Incremental_projection_updates_current_facts_relations_and_deletes()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        var registry = new SourceRegistry([MostaqlSource.Instance]);
        var projectId = registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(703)))).Primitive.Value;
        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"""
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, description, budget, delivery_days,
                     project_status, client_name, enrichment_status, discovered_at, enriched_at)
                VALUES
                    ($id, 'mostaql', 703, 'Before incremental update', '{InertUrlGenerator.SiteProject(703)}',
                     'Incremental synthetic', '150', 7, 'Open', 'Synthetic owner', 'Enriched',
                     '2026-11-28T10:00:00Z', '2026-11-28T10:01:00Z');
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }

        var snapshots = new SnapshotSeeder(factory);
        var relations = new ProjectRelationsSeeder(factory);
        await snapshots.SeedAsync(new SnapshotSeed(
            SourceId.Mostaql,
            703,
            projectId,
            new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero),
            "incremental-original",
            "incremental-test"));

        using var projection = new DuckDbAnalyticsProjection(
            factory,
            options,
            new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))),
            new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))));
        var first = await projection.RefreshAsync();
        Assert.True(first.IsOk.Value, first.IsError.Value ? first.Error.ToString() : null);
        Assert.Equal(1L, first.Value.ProjectedProjects.Value);
        Assert.Equal(1L, first.Value.ProjectedObservations.Value);

        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                UPDATE projects SET title = 'After incremental update' WHERE project_id = $id;
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }

        await relations.SeedSkillAsync(new ProjectSkillSeed(projectId, "Incremental skill"));

        var second = await projection.RefreshAsync();
        Assert.True(second.IsOk.Value, second.IsError.Value ? second.Error.ToString() : null);
        Assert.Equal(1L, second.Value.ProjectedProjects.Value);
        Assert.Equal(1L, second.Value.ProjectedObservations.Value);
        var projects = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT title FROM projection_projects WHERE source_id = 'mostaql' AND project_key = 'mostaql:703';")),
            [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(projects.IsOk.Value, projects.IsError.Value ? projects.Error.ToString() : null);
        Assert.Equal("After incremental update", Assert.Single(projects.Value).Text(NonEmptyString.From(PlainString.From("title"))).Value);
        var skills = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT skill_name FROM projection_project_skills WHERE source_id = 'mostaql' AND project_key = 'mostaql:703';")),
            [], PositiveInt.From(PlainInt.From(10)));
        Assert.True(skills.IsOk.Value, skills.IsError.Value ? skills.Error.ToString() : null);
        Assert.Equal("Incremental skill", Assert.Single(skills.Value).Text(NonEmptyString.From(PlainString.From("skill_name"))).Value);

        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                DELETE FROM project_skills WHERE project_id = $id;
                DELETE FROM project_snapshots WHERE project_id = $id;
                DELETE FROM projects WHERE project_id = $id;
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.ExecuteNonQuery();
        }

        var third = await projection.RefreshAsync();
        Assert.True(third.IsOk.Value, third.IsError.Value ? third.Error.ToString() : null);
        Assert.Equal(0L, third.Value.ProjectedProjects.Value);
        Assert.Equal(0L, third.Value.ProjectedObservations.Value);
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(factory,
            "SELECT COUNT(*) FROM ingestion_outbox WHERE processed_at IS NULL;"), System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// ADR-0023 anti-poisoning proof: a Silver row whose honest shape is
    /// <c>budget_shape='unset'</c> must contribute NULL bounds to the DuckDB
    /// projection — never a zero, never a fabricated midpoint — so medians and
    /// sums only ever see real numeric budgets, and the unset rows are counted
    /// separately (<c>unset_budget_count</c>).
    /// </summary>
    [Fact]
    public async Task Unset_budget_shape_never_poisons_aggregates()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        var registry = new SourceRegistry([MostaqlSource.Instance]);

        // Two numeric-budget rows + one honest 'unset' row (the elharefa 0/0
        // sentinel shape). Internal ids come from the source band registry.
        var rows = new (long SiteId, string Budget, string? Shape, double? Min, double? Max, string? Currency, string? Client, string? DurationShape, int? Days)[]
        {
            (801, "500 - 900 EGP", "range", 500, 900, "EGP", "Client A", "exact_days", 10),
            (802, "200 USD", "exact", 200, 200, "USD", "Client B", "exact_days", 5),
            (803, null!, "unset", null, null, null, null, "bucket", null),
        };
        foreach (var (siteId, budget, shape, min, max, currency, client, durationShape, days) in rows)
        {
            var projectId = registry.ToInternalProjectId(
                new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(siteId)))).Primitive.Value;
            using var sqlite = factory.CreateConnection();
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, budget,
                     budget_shape, budget_min, budget_max, budget_currency,
                     duration_shape, client_identity_state, client_name,
                     delivery_days, project_status, enrichment_status,
                     discovered_at, enriched_at)
                VALUES
                    ($id, 'mostaql', $site, 'Anti-poison synthetic', $url,
                     $budget, $shape, $min, $max, $currency,
                     $dshape, $cidentity, $client,
                     $days, 'Open', 'Enriched',
                     '2026-12-01T10:00:00Z', '2026-12-01T10:01:00Z');
                """;
            command.Parameters.AddWithValue("$id", projectId);
            command.Parameters.AddWithValue("$site", siteId);
            command.Parameters.AddWithValue("$budget", (object?)budget ?? DBNull.Value);
            command.Parameters.AddWithValue("$shape", shape);
            command.Parameters.AddWithValue("$min", (object?)min ?? DBNull.Value);
            command.Parameters.AddWithValue("$max", (object?)max ?? DBNull.Value);
            command.Parameters.AddWithValue("$currency", (object?)currency ?? DBNull.Value);
            command.Parameters.AddWithValue("$dshape", durationShape);
            command.Parameters.AddWithValue("$cidentity", client is null ? "auth_gated" : "named");
            command.Parameters.AddWithValue("$client", (object?)client ?? DBNull.Value);
            command.Parameters.AddWithValue("$days", (object?)days ?? DBNull.Value);
            command.Parameters.AddWithValue("$url", InertUrlGenerator.Project(SourceId.Mostaql, siteId));
            command.ExecuteNonQuery();
        }

        using var projection = new DuckDbAnalyticsProjection(
            factory,
            options,
            new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))),
            new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))));
        var refresh = await projection.RefreshAsync();
        Assert.True(refresh.IsOk.Value, refresh.IsError.Value ? refresh.Error.ToString() : null);

        // The unset row lands with shape 'unset' and NULL bounds — no zero, no midpoint.
        var unset = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From(
                "SELECT budget_shape, budget_min, budget_max, budget_mid FROM projection_projects WHERE project_key = 'mostaql:803';")),
            [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(unset.IsOk.Value, unset.IsError.Value ? unset.Error.ToString() : null);
        var unsetRow = Assert.Single(unset.Value);
        Assert.Equal("unset", unsetRow.Text(NonEmptyString.From(PlainString.From("budget_shape"))).Value);
        Assert.Null(unsetRow.NullableDouble(NonEmptyString.From(PlainString.From("budget_min"))));
        Assert.Null(unsetRow.NullableDouble(NonEmptyString.From(PlainString.From("budget_max"))));
        Assert.Null(unsetRow.NullableDouble(NonEmptyString.From(PlainString.From("budget_mid"))));

        // Aggregates see only the two numeric rows: median of {700, 200} = 450,
        // and the unset row is excluded from the known-budget count.
        var agg = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("""
                SELECT MEDIAN(budget_mid) AS med, COUNT(*) FILTER (WHERE budget_mid IS NOT NULL) AS known
                FROM projection_projects;
                """)),
            [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(agg.IsOk.Value, agg.IsError.Value ? agg.Error.ToString() : null);
        var aggRow = Assert.Single(agg.Value);
        Assert.Equal(450.0, aggRow.NullableDouble(NonEmptyString.From(PlainString.From("med")))?.Value ?? double.NaN, 0.001);
        Assert.Equal(2L, aggRow.Long(NonEmptyString.From(PlainString.From("known"))).Value);

        // The dashboard-facing count separates honest absences from real budgets.
        var counted = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From(
                "SELECT COUNT(*) FILTER (WHERE budget_shape = 'unset') AS unset_count FROM projection_projects;")),
            [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(counted.IsOk.Value, counted.IsError.Value ? counted.Error.ToString() : null);
        Assert.Equal(1L, Assert.Single(counted.Value).Long(NonEmptyString.From(PlainString.From("unset_count"))).Value);
    }

    private static async Task DowngradeOutboxShapeAsync(SqliteConnectionFactory factory)
    {
        using var sqlite = factory.CreateConnection();
        var triggers = new List<string>();
        using (var read = sqlite.CreateCommand())
        {
            read.CommandText = "SELECT name FROM sqlite_master WHERE type = 'trigger';";
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                triggers.Add(reader.GetString(0));
            }
        }

        using var transaction = sqlite.BeginTransaction();
        foreach (var trigger in triggers)
        {
            using var drop = sqlite.CreateCommand();
            drop.Transaction = transaction;
            drop.CommandText = $"DROP TRIGGER IF EXISTS \"{trigger.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
            drop.ExecuteNonQuery();
        }

        using (var command = sqlite.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                DROP TABLE ingestion_outbox;
                CREATE TABLE ingestion_outbox (
                    id TEXT PRIMARY KEY,
                    source_id TEXT NOT NULL,
                    event_type TEXT NOT NULL,
                    aggregate_key TEXT NOT NULL,
                    payload_json TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    processed_at TEXT,
                    attempts INTEGER NOT NULL DEFAULT 0,
                    last_error_code TEXT
                );
                INSERT INTO ingestion_outbox
                    (id, source_id, event_type, aggregate_key, payload_json, created_at)
                VALUES
                    ('legacy-event', 'mostaql', 'legacy', 'legacy', '{}', '2026-11-01T00:00:00Z');

                DROP TABLE projection_watermarks;
                CREATE TABLE projection_watermarks (
                    projection_name TEXT PRIMARY KEY,
                    source_id TEXT NOT NULL,
                    watermark_utc TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                INSERT INTO projection_watermarks VALUES
                    ('duckdb-analytics', 'mostaql', '2026-11-01T00:00:00Z', '2026-11-01T00:00:00Z');

                DROP TABLE analytics_outbox_backfill;
                """;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static async Task<object?> ScalarAsync(
        SqliteConnectionFactory factory,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var sqlite = factory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return await command.ExecuteScalarAsync();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
