using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Tests;

public sealed class SchemaMigrationTests
{
    [Fact]
    public async Task Install_is_versioned_idempotent_and_does_not_duplicate_ingestion_tables()
    {
        using var fixture = new SchemaFixture();

        await AdminSchemaInstaller.InstallAsync(fixture.Factory);
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);

        Assert.Equal(4, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_schema_migrations;"));
        Assert.Equal((long)AdminSchemaInstaller.Version, await fixture.ReadInt64Async(
            "SELECT MAX(version) FROM admin_schema_migrations;"));
        Assert.Equal(6, await fixture.ReadInt64Async(
            """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name IN
                ('project_bids','telemetry_events','projection_watermarks','archive_manifest','audit_log','ingestion_outbox');
            """));
        Assert.Equal(6, await fixture.ReadInt64Async(
            """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name IN
                ('admin_source_state','admin_project_state','project_snapshots','lifecycle_events','admin_work_items','job_runs');
            """));
    }

    [Fact]
    public async Task Failed_migration_rolls_back_ddl_and_can_be_retried()
    {
        using var fixture = new SchemaFixture();
        await fixture.ExecuteNonQueryAsync("CREATE TABLE telemetry_events (id INTEGER PRIMARY KEY);");

        await Assert.ThrowsAsync<SqliteException>(() => AdminSchemaInstaller.InstallAsync(fixture.Factory));

        Assert.False(await fixture.TableExistsAsync("project_bids"));
        Assert.False(await fixture.TableExistsAsync("admin_source_state"));
        Assert.False(await fixture.TableExistsAsync("admin_schema_migrations"));
        Assert.True(await fixture.TableExistsAsync("telemetry_events"));

        await fixture.ExecuteNonQueryAsync("DROP TABLE telemetry_events;");
        await AdminSchemaInstaller.InstallAsync(fixture.Factory);

        Assert.True(await fixture.TableExistsAsync("project_bids"));
        Assert.Equal(4, await fixture.ReadInt64Async(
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

    private sealed class SchemaFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            "mostaqlk-admin-migrations-" + Guid.NewGuid().ToString("N"));

        public SchemaFixture()
        {
            Directory.CreateDirectory(_directory);
            Factory = new SqliteConnectionFactory(Path.Combine(_directory, "admin_live.db"), ensureSchema: false);
        }

        public SqliteConnectionFactory Factory { get; }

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

        public async Task<long> ReadInt64Async(string sql)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }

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
            return Convert.ToInt64(await command.ExecuteScalarAsync()) == 1;
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
    }
}
