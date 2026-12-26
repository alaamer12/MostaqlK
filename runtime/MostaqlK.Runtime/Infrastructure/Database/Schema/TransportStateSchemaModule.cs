using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Composable SQLite schema module for the transport ladder hysteresis state
/// (<c>ModuleId = "runtime.transport_state"</c>, version 1): one row per source recording the
/// persisted <c>active_tier</c>, consecutive block count, escalation bookkeeping, and the next
/// scheduled <c>Requests</c> probe instant. Depends on <c>core</c> only for ordering; the table
/// deliberately carries NO foreign key to <c>sources</c>/<c>projects</c> so rows for removed
/// sources stay inert (plugin/method Law #13 — never crash startup).
/// </summary>
public sealed class TransportStateSchemaModule : ISchemaModule
{
    /// <summary>Module identity shared by migrators and tests.</summary>
    public static readonly SchemaModuleId TransportStateModuleId =
        SchemaModuleId.From(PlainString.From("runtime.transport_state"));

    private const string MigrationV1Sql = """
        -- 3NF durable Auto-ladder hysteresis: one row per source, dumb-store law
        -- (INTEGER >= 0 CHECKs, UTC ISO-8601 "O" TEXT, zero wall-clock SQL defaults).
        CREATE TABLE IF NOT EXISTS source_transport_state (
            source_id          TEXT PRIMARY KEY,
            active_tier        TEXT NOT NULL CHECK (active_tier IN ('requests', 'cffi')),
            consecutive_blocks INTEGER NOT NULL DEFAULT 0 CHECK (consecutive_blocks >= 0),
            escalation_count   INTEGER NOT NULL DEFAULT 0 CHECK (escalation_count >= 0),
            escalated_at_utc   TEXT NULL,
            next_probe_at_utc  TEXT NULL,
            last_signal_kind   TEXT NULL,
            updated_at_utc     TEXT NOT NULL
        );
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("transport_state_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    /// <inheritdoc />
    public SchemaModuleId ModuleId => TransportStateModuleId;

    /// <inheritdoc />
    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(1));

    /// <inheritdoc />
    public IReadOnlyList<SchemaModuleId> DependsOn { get; } = [CoreSchemaCatalog.CoreModuleId];

    /// <inheritdoc />
    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    /// <inheritdoc />
    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'source_transport_state';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
