using Microsoft.Data.Sqlite;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Contract for a composable SQLite schema module. Core defines the shared base tables; each
/// host application (MAUI desktop, Blazor admin, etc.) can register additional modules that
/// extend the database via 1:1 sidecar tables, indexes, triggers, or views without duplicating
/// or mutating core migration definitions.
/// </summary>
public interface ISchemaModule
{
    public SchemaModuleId ModuleId { get; }

    public PositiveInt CurrentVersion { get; }

    public IReadOnlyList<SchemaModuleId> DependsOn { get; }

    public PlainString? BootstrapSql => null;

    public IReadOnlyList<SchemaMigration> Migrations { get; }

    /// <summary>
    /// When true, <see cref="DetectLegacyVersion"/> remains authoritative even after
    /// <c>schema_module_migrations</c> is populated (for example, <c>PRAGMA user_version</c> on Core).
    /// </summary>
    public PlainBool IsAuthoritativeExternalVersion => PlainBool.False;

    /// <summary>
    /// Probes legacy version tracking (such as <c>PRAGMA user_version</c> or pre-modular migration
    /// tables) when <c>schema_module_migrations</c> has no record for this module yet.
    /// </summary>
    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection) => null;

    /// <summary>
    /// Runs optional idempotent post-migration work (e.g. syncing <c>PRAGMA user_version</c> or
    /// backfilling projections/triggers) after all pending steps for this module have committed.
    /// </summary>
    public void OnAfterApply(SqliteConnection connection, NonNegativeInt previousVersion, NonNegativeInt appliedVersion)
    {
    }
}
