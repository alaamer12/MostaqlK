using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Persistence;

public static class AdminDatabaseMigrator
{
    public static async Task InstallAsync(
        SqliteConnectionFactory factory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = factory.CreateConnection();
        SqliteConnectionFactory.EnsureSchema(connection);

        var legacyIngestion = await TableExistsAsync(connection, "admin_schema_migrations", cancellationToken).ConfigureAwait(false);
        var legacyOperational = await TableExistsAsync(connection, "admin_operational_schema_migrations", cancellationToken).ConfigureAwait(false);

        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS admin_schema_migrations (
                version INTEGER PRIMARY KEY,
                applied_at_utc TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        command.CommandText = "SELECT COALESCE(MAX(version), 0) FROM admin_schema_migrations;";
        var current = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        if (current > AdminSchemaInstaller.Version)
        {
            throw new InvalidOperationException(
                $"Admin database schema version {current} is newer than supported version {AdminSchemaInstaller.Version}.");
        }

        if (legacyIngestion && current < 2)
        {
            await RecordVersionAsync(command, 1, cancellationToken).ConfigureAwait(false);
            await RecordVersionAsync(command, 2, cancellationToken).ConfigureAwait(false);
            current = 2;
        }

        if (current < 1)
        {
            await RecordVersionAsync(command, 1, cancellationToken).ConfigureAwait(false);
            current = 1;
        }

        if (current < 2)
        {
            command.CommandText = IngestionSchema.SchemaSql;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await RecordVersionAsync(command, 2, cancellationToken).ConfigureAwait(false);
            current = 2;
        }

        if (current < 3)
        {
            if (!legacyOperational)
            {
                command.CommandText = AdminSchemaInstaller.Migration0001Sql;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await RecordVersionAsync(command, 3, cancellationToken).ConfigureAwait(false);
        }

        if (current < 4)
        {
            command.CommandText = IngestionSchema.SnapshotFactsMigrationSql;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await RecordVersionAsync(command, 4, cancellationToken).ConfigureAwait(false);
        }

        await AnalyticsPersistenceSchema.EnsureAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task RecordVersionAsync(
        SqliteCommand command,
        int version,
        CancellationToken cancellationToken)
    {
        command.CommandText = """
            INSERT OR IGNORE INTO admin_schema_migrations (version, applied_at_utc)
            VALUES ($version, $appliedAt);
            """;
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", tableName);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }
}
