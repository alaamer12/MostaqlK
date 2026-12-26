using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for the /ff server authority
/// (<c>ModuleId = "admin.feature_flags"</c>, version 1): normalized
/// <c>ff_definitions</c> / <c>ff_targeting_rules</c> / <c>ff_rule_capabilities</c> /
/// <c>ff_overrides</c> tables — strict 3NF, zero JSON rule blobs, <c>INTEGER</c>
/// <c>0</c>/<c>1</c> booleans with CHECK, UTC ISO-8601 <c>"O"</c> timestamps written
/// by the application (never <c>datetime('now')</c>). Depends on <c>core</c> only;
/// the flag authority is independent of ingestion and the Platform API feed.
/// </summary>
public sealed class AdminFeatureFlagSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId FeatureFlagsModuleId =
        SchemaModuleId.From(PlainString.From("admin.feature_flags"));

    private const string MigrationV1Sql = """
        -- 1. Flag definitions (single source of metadata; mirrors docs/feature-flags/README.md)
        CREATE TABLE IF NOT EXISTS ff_definitions (
            flag_key       TEXT PRIMARY KEY,
            type           TEXT NOT NULL CHECK (type IN ('ops', 'release', 'experiment', 'permission')),
            mode           TEXT NOT NULL CHECK (mode IN ('soft_gate', 'hard_off')),
            status         TEXT NOT NULL CHECK (status IN ('draft', 'rolling_out', 'on', 'off', 'retired')),
            parent_key     TEXT NULL,
            owner          TEXT NOT NULL,
            safe_default   INTEGER NOT NULL CHECK (safe_default IN (0, 1)),
            review_by_utc  TEXT NOT NULL,
            cleanup_ticket TEXT NULL,
            description    TEXT NOT NULL,
            row_version    INTEGER NOT NULL DEFAULT 1,
            updated_at_utc TEXT NOT NULL,
            FOREIGN KEY (parent_key) REFERENCES ff_definitions(flag_key)
        );

        -- 2. Declarative 4D targeting rules (NULL column = wildcard; mapped 1:1 to FlagTargetingRule)
        CREATE TABLE IF NOT EXISTS ff_targeting_rules (
            rule_id          TEXT PRIMARY KEY,
            flag_key         TEXT NOT NULL,
            priority         INTEGER NOT NULL,
            enabled          INTEGER NOT NULL CHECK (enabled IN (0, 1)),
            surface          TEXT NULL,
            channel          TEXT NULL CHECK (channel IS NULL OR channel IN ('stable', 'canary')),
            environment      TEXT NULL CHECK (environment IS NULL OR environment IN ('development', 'test', 'staging', 'production')),
            source_id        TEXT NULL,
            min_app_version  TEXT NULL,
            rollout_permille INTEGER NOT NULL DEFAULT 10000 CHECK (rollout_permille BETWEEN 0 AND 10000),
            UNIQUE (flag_key, priority),
            FOREIGN KEY (flag_key) REFERENCES ff_definitions(flag_key) ON DELETE CASCADE
        );

        -- 3. 1NF/3NF required client capabilities per rule (zero JSON array!)
        CREATE TABLE IF NOT EXISTS ff_rule_capabilities (
            rule_id       TEXT NOT NULL,
            capability_id TEXT NOT NULL,
            PRIMARY KEY (rule_id, capability_id),
            FOREIGN KEY (rule_id) REFERENCES ff_targeting_rules(rule_id) ON DELETE CASCADE
        );

        -- 4. Scoped operational overrides (time-bounded kill switches; audited in audit_log)
        CREATE TABLE IF NOT EXISTS ff_overrides (
            override_id    TEXT PRIMARY KEY,
            flag_key       TEXT NOT NULL,
            surface        TEXT NULL,
            channel        TEXT NULL CHECK (channel IS NULL OR channel IN ('stable', 'canary')),
            environment    TEXT NULL CHECK (environment IS NULL OR environment IN ('development', 'test', 'staging', 'production')),
            source_id      TEXT NULL,
            enabled        INTEGER NOT NULL CHECK (enabled IN (0, 1)),
            reason         TEXT NOT NULL,
            actor_id       TEXT NOT NULL,
            expires_at_utc TEXT NULL,
            updated_at_utc TEXT NOT NULL,
            FOREIGN KEY (flag_key) REFERENCES ff_definitions(flag_key) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS ix_ff_overrides_flag_expires
            ON ff_overrides (flag_key, expires_at_utc);
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("feature_flags_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    public SchemaModuleId ModuleId => FeatureFlagsModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(1));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } =
    [
        CoreSchemaCatalog.CoreModuleId,
    ];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ff_definitions';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
