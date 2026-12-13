using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Analytics;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for Admin analytics outbox, projection watermarks,
/// archive manifest extensions, and snapshot/outbox triggers (<c>ModuleId = "admin.analytics"</c>).
/// </summary>
public sealed class AdminAnalyticsSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId AnalyticsModuleId = SchemaModuleId.From(PlainString.From("admin.analytics"));

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("analytics_persistence_bootstrap")),
            NonEmptyString.From(PlainString.From("SELECT 1;")),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From("SELECT 1;"))),
    ]);

    public SchemaModuleId ModuleId => AnalyticsModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(1));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } =
    [
        CoreSchemaCatalog.CoreModuleId,
        AdminIngestionSchemaModule.IngestionModuleId,
    ];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'analytics_outbox_backfill';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }

    public void OnAfterApply(SqliteConnection connection, NonNegativeInt previousVersion, NonNegativeInt appliedVersion)
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
#pragma warning disable VSTHRD002 // ISchemaModule.OnAfterApply is synchronous by interface contract.
        AnalyticsPersistenceSchema.EnsureAsync(connection, transaction, CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        transaction.Commit();
    }
}
