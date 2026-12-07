using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Analytics;
using MostaqlK.Infrastructure.Database.Schema;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for Admin analytics outbox, projection watermarks,
/// archive manifest extensions, and snapshot/outbox triggers (<c>ModuleId = "admin.analytics"</c>).
/// </summary>
public sealed class AdminAnalyticsSchemaModule : ISchemaModule
{
    public const string AnalyticsModuleId = "admin.analytics";

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            1,
            "analytics_persistence_bootstrap",
            "SELECT 1;",
            EmbeddedSqlLoader.ComputeChecksum("SELECT 1;")),
    ]);

    public string ModuleId => AnalyticsModuleId;

    public int CurrentVersion => 1;

    public IReadOnlyList<string> DependsOn { get; } =
    [
        CoreSchemaCatalog.CoreModuleId,
        AdminIngestionSchemaModule.IngestionModuleId,
    ];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public int? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'analytics_outbox_backfill';";
        return command.ExecuteScalar() is not null ? 1 : null;
    }

    public void OnAfterApply(SqliteConnection connection, int previousVersion, int appliedVersion)
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        AnalyticsPersistenceSchema.EnsureAsync(connection, transaction, CancellationToken.None).GetAwaiter().GetResult();
        transaction.Commit();
    }
}
