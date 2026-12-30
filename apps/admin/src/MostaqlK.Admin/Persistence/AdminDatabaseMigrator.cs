using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Sources.Elharefa.Persistence;
using MostaqlK.Sources.Mostaql.Persistence;
using MostaqlK.Sources.Nafezly.Persistence;
using MostaqlK.Sources.Upwork.Persistence;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Entry point for installing and upgrading the Admin SQLite schema modules
/// (<c>core</c>, source Bronze modules for active project references,
/// <c>admin.ingestion</c>, <c>admin.analytics</c>, <c>admin.platform_api</c>,
/// <c>admin.feature_flags</c>, <c>admin.entitlements</c>, and <c>transport.state</c>).
/// Note: <c>UpworkBronzeSchemaModule</c> is pending the <c>MostaqlK.Sources.Upwork</c>
/// project reference in <c>MostaqlK.Admin.csproj</c>.
/// </summary>
public static class AdminDatabaseMigrator
{
    private static readonly ISchemaModule[] Modules =
    [
        new CoreSchemaModule(),
        new MostaqlBronzeSchemaModule(),
        new NafezlyBronzeSchemaModule(),
        new UpworkBronzeSchemaModule(),
        new ElharefaBronzeSchemaModule(),
        new AdminIngestionSchemaModule(),
        new AdminAnalyticsSchemaModule(),
        new AdminPlatformApiSchemaModule(),
        new AdminFeatureFlagSchemaModule(),
        new AdminEntitlementSchemaModule(),
        new TransportStateSchemaModule(),
    ];

    public static async Task InstallAsync(
        SqliteConnectionFactory factory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SqliteConnection connection = factory.CreateConnection();

        if (await TableExistsAsync(connection, "admin_schema_migrations", cancellationToken).ConfigureAwait(false))
        {
            using SqliteCommand checkVersion = connection.CreateCommand();
            checkVersion.CommandText = "SELECT COALESCE(MAX(version), 0) FROM admin_schema_migrations;";
            int current = Convert.ToInt32(
                await checkVersion.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);

            if (current > AdminSchemaInstaller.Version)
            {
                throw new InvalidOperationException(
                    $"Admin database schema version {current} is newer than supported version {AdminSchemaInstaller.Version}.");
            }
        }

        SqliteConnectionFactory.EnsureSchema(connection, Modules);
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", tableName);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }
}
