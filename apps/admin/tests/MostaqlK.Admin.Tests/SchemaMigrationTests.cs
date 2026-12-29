using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class SchemaMigrationTests
{
    [Fact]
    public async Task Install_is_versioned_idempotent_and_does_not_duplicate_ingestion_tables()
    {
        using var fixture = new SchemaFixture();

        await AdminSchemaInstaller.InstallAsync(fixture.Factory);
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);

        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_schema_migrations;"));
        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async(
            "SELECT MAX(version) FROM admin_schema_migrations;"));
        Assert.Equal(6, await fixture.ReadInt64Async(
            """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name IN
                ('project_bid_observations','telemetry_events','projection_watermarks','archive_manifest','audit_log','ingestion_outbox');
            """));
        Assert.Equal(6, await fixture.ReadInt64Async(
            """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name IN
                ('admin_source_state','admin_project_state','project_snapshots','lifecycle_events','admin_work_items','job_runs');
            """));
        Assert.True(await fixture.TableExistsAsync("field_drift_events"));
    }

    [Fact]
    public async Task Failed_migration_rolls_back_ddl_and_can_be_retried()
    {
        using var fixture = new SchemaFixture();
        await fixture.ExecuteNonQueryAsync("CREATE TABLE telemetry_events (id INTEGER PRIMARY KEY);");

        await Assert.ThrowsAsync<SqliteException>(() => AdminSchemaInstaller.InstallAsync(fixture.Factory));

        Assert.False(await fixture.TableExistsAsync("project_bid_observations"));
        Assert.False(await fixture.TableExistsAsync("admin_source_state"));
        Assert.False(await fixture.TableExistsAsync("admin_schema_migrations"));
        Assert.True(await fixture.TableExistsAsync("telemetry_events"));

        await fixture.ExecuteNonQueryAsync("DROP TABLE telemetry_events;");
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);

        Assert.True(await fixture.TableExistsAsync("project_bid_observations"));
        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_schema_migrations;"));
    }

    [Fact]
    public async Task Newer_schema_is_rejected_without_mutating_the_database()
    {
        using var fixture = new SchemaFixture();
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);
        await fixture.ExecuteNonQueryAsync(
            """
            INSERT INTO admin_schema_migrations (version, applied_at_utc)
            VALUES (@version, @appliedAt);
            """,
            ("@version", AdminSchemaInstaller.Version + 1),
            ("@appliedAt", DateTimeOffset.UtcNow.ToString("O")));
        var objectCount = await fixture.ReadInt64Async("SELECT COUNT(*) FROM sqlite_master;");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AdminSchemaInstaller.InstallAsync(fixture.Factory));

        Assert.Contains("newer", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(objectCount, await fixture.ReadInt64Async("SELECT COUNT(*) FROM sqlite_master;"));
    }

    [Fact]
    public async Task Legacy_v4_project_bids_migrates_losslessly_to_project_bid_observations()
    {
        using var fixture = new SchemaFixture();
        using (SqliteConnection connection = fixture.Factory.CreateConnection())
        {
            SqliteConnectionFactory.EnsureSchema(connection, [new CoreSchemaModule()]);

            var ingestionModule = new AdminIngestionSchemaModule();
            foreach (SchemaMigration step in ingestionModule.Migrations.Where(m => m.Version.Value <= 4).OrderBy(m => m.Version))
            {
                using SqliteCommand cmd = connection.CreateCommand();
                cmd.CommandText = step.Sql.Value;
                await cmd.ExecuteNonQueryAsync();
            }

            using SqliteCommand legacyMeta = connection.CreateCommand();
            legacyMeta.CommandText = """
                CREATE TABLE admin_schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_at_utc TEXT NOT NULL
                );
                INSERT INTO admin_schema_migrations (version, applied_at_utc) VALUES
                    (1, '2026-10-01T00:00:00Z'),
                    (2, '2026-10-01T00:00:00Z'),
                    (3, '2026-10-01T00:00:00Z'),
                    (4, '2026-10-01T00:00:00Z');
                INSERT INTO project_bids
                    (source_id, site_project_id, bidder_key, bid_amount_text, bid_days, observed_at, payload_json)
                VALUES
                    ('mostaql', 1001, 'performer-a', '250.75', 5, '2026-10-01T12:00:00Z', '{"amount":250.75,"days":5}'),
                    ('nafezly', 2002, 'performer-b', ' 100 ', 3, '2026-10-02T08:30:00Z', '{"amount":100,"days":3}'),
                    ('mostaql', 1003, 'performer-c', 'negotiable', NULL, '2026-10-03T09:00:00Z', '{"state":"pending"}'),
                    ('mostaql', 1004, 'performer-d', NULL, 7, '2026-10-04T10:00:00Z', NULL);
                """;
            await legacyMeta.ExecuteNonQueryAsync();
        }

        await AdminSchemaInstaller.InstallAsync(fixture.Factory);
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);

        Assert.False(await fixture.TableExistsAsync("project_bids"));
        Assert.True(await fixture.TableExistsAsync("project_bid_observations"));
        Assert.Equal(4L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_bid_observations;"));
        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async("SELECT MAX(version) FROM admin_schema_migrations;"));
        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async(
            "SELECT MAX(version) FROM schema_module_migrations WHERE module_id = 'admin.ingestion';"));
        Assert.Equal(1L, await fixture.ReadInt64Async(
            "SELECT MAX(version) FROM schema_module_migrations WHERE module_id = 'admin.analytics';"));
        Assert.True(await fixture.TableExistsAsync("field_drift_events"));

        using (SqliteConnection verify = fixture.Factory.CreateConnection())
        {
            using SqliteCommand readBids = verify.CreateCommand();
            readBids.CommandText = """
                SELECT source_id, site_project_id, performer_key, bid_amount, bid_amount_text,
                       delivered_days, observed_at_utc, payload_json
                FROM project_bid_observations
                ORDER BY observed_at_utc ASC;
                """;
            using SqliteDataReader reader = await readBids.ExecuteReaderAsync();

            Assert.True(await reader.ReadAsync());
            Assert.Equal("mostaql", reader.GetString(0));
            Assert.Equal(1001L, reader.GetInt64(1));
            Assert.Equal("performer-a", reader.GetString(2));
            Assert.Equal(250.75d, reader.GetDouble(3), precision: 2);
            Assert.Equal("250.75", reader.GetString(4));
            Assert.Equal(5L, reader.GetInt64(5));
            Assert.Equal("2026-10-01T12:00:00Z", reader.GetString(6));
            Assert.Equal("""{"amount":250.75,"days":5}""", reader.GetString(7));

            Assert.True(await reader.ReadAsync());
            Assert.Equal("nafezly", reader.GetString(0));
            Assert.Equal(2002L, reader.GetInt64(1));
            Assert.Equal("performer-b", reader.GetString(2));
            Assert.Equal(100d, reader.GetDouble(3), precision: 2);
            Assert.Equal(" 100 ", reader.GetString(4));
            Assert.Equal(3L, reader.GetInt64(5));
            Assert.Equal("2026-10-02T08:30:00Z", reader.GetString(6));
            Assert.Equal("""{"amount":100,"days":3}""", reader.GetString(7));

            Assert.True(await reader.ReadAsync());
            Assert.Equal("mostaql", reader.GetString(0));
            Assert.Equal(1003L, reader.GetInt64(1));
            Assert.Equal("performer-c", reader.GetString(2));
            Assert.True(reader.IsDBNull(3));
            Assert.Equal("negotiable", reader.GetString(4));
            Assert.True(reader.IsDBNull(5));
            Assert.Equal("2026-10-03T09:00:00Z", reader.GetString(6));
            Assert.Equal("""{"state":"pending"}""", reader.GetString(7));

            Assert.True(await reader.ReadAsync());
            Assert.Equal("mostaql", reader.GetString(0));
            Assert.Equal(1004L, reader.GetInt64(1));
            Assert.Equal("performer-d", reader.GetString(2));
            Assert.True(reader.IsDBNull(3));
            Assert.True(reader.IsDBNull(4));
            Assert.Equal(7L, reader.GetInt64(5));
            Assert.Equal("2026-10-04T10:00:00Z", reader.GetString(6));
            Assert.True(reader.IsDBNull(7));

            Assert.False(await reader.ReadAsync());

            using SqliteCommand readCols = verify.CreateCommand();
            readCols.CommandText = "PRAGMA table_info(project_snapshots);";
            var snapshotColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using SqliteDataReader colReader = await readCols.ExecuteReaderAsync();
            while (await colReader.ReadAsync())
            {
                snapshotColumns.Add(colReader.GetString(1));
            }

            Assert.Contains("client_meta", snapshotColumns);
            Assert.Contains("project_type", snapshotColumns);
            Assert.Contains("renewal_period", snapshotColumns);
            Assert.Contains("executor_name", snapshotColumns);
            Assert.Contains("enrichment_error", snapshotColumns);
            Assert.Contains("enrichment_error_at", snapshotColumns);
            Assert.Contains("budget_shape", snapshotColumns);
            Assert.Contains("budget_currency_iso", snapshotColumns);
            Assert.Contains("budget_billing_unit", snapshotColumns);
            Assert.Contains("budget_quality_status", snapshotColumns);
            Assert.Contains("drift_notes_json", snapshotColumns);
        }
    }

    [Fact]
    public async Task Core_current_schema_is_normalized_fk_clean_and_fk_pragma_restored()
    {
        using var fixture = new SchemaFixture();
        using (SqliteConnection connection = fixture.Factory.CreateConnection())
        {
            SqliteConnectionFactory.EnsureSchema(connection, [new CoreSchemaModule()]);
        }

        using (SqliteConnection verify = fixture.Factory.CreateConnection())
        {
            // Table-rebuild migrations toggle PRAGMA foreign_keys off outside their
            // transaction; the runner must always restore it before returning.
            using (SqliteCommand pragma = verify.CreateCommand())
            {
                pragma.CommandText = "PRAGMA foreign_keys;";
                Assert.Equal(1L, (long)(await pragma.ExecuteScalarAsync())!);
            }

            using (SqliteCommand check = verify.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM pragma_foreign_key_check;";
                Assert.Equal(0L, (long)(await check.ExecuteScalarAsync())!);
            }

            foreach (var table in new[]
                     {
                         "project_read_state", "user_profile_missing_fields",
                     })
            {
                Assert.True(await fixture.TableExistsAsync(table), $"{table} exists after core v14");
            }

            using (SqliteCommand cols = verify.CreateCommand())
            {
                cols.CommandText = "SELECT name FROM pragma_table_info('projects');";
                var names = new List<string>();
                using var reader = await cols.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    names.Add(reader.GetString(0));
                }

                Assert.DoesNotContain(names, n => string.Equals(n, "is_unread", StringComparison.Ordinal));
                // core v16: 24 normalized columns + 7 medallion shape columns (ADR-0023).
                Assert.Equal(31, names.Count);
                Assert.Contains(names, n => string.Equals(n, "budget_shape", StringComparison.Ordinal));
                Assert.Contains(names, n => string.Equals(n, "client_identity_state", StringComparison.Ordinal));
                Assert.Contains(names, n => string.Equals(n, "bronze_synced_at_utc", StringComparison.Ordinal));
            }
        }
    }

    private sealed class SchemaFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            "mostaqlk-admin-migrations-" + Guid.NewGuid().ToString("N"));

        public SchemaFixture()
        {
            Directory.CreateDirectory(_directory);
            Factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(_directory, "admin_live.db"))), ensureSchema: false);
        }

        public SqliteConnectionFactory Factory { get; }

        // boundary: ADO.NET/SQLite helper
        public async Task ExecuteNonQueryAsync(
            string sql,
            params (string Name, object? Value)[] parameters)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        // boundary: ADO.NET/SQLite helper
        public async Task<long> ReadInt64Async(string sql)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        }

        // boundary: ADO.NET/SQLite helper
        public async Task<bool> TableExistsAsync(string tableName)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT EXISTS(
                    SELECT 1 FROM sqlite_master
                    WHERE type = 'table' AND name = @tableName
                );
                """;
            command.Parameters.AddWithValue("@tableName", tableName);
            return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) == 1;
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
    }
}
