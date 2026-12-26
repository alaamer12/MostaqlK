using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Composable SQLite schema module for the access-vessel commercial authority
/// (ADR-0021, <c>ModuleId = "admin.entitlements"</c>, version 1): seven
/// normalized 3NF tables — plans, per-plan feature entitlements, quota limits,
/// plan config bounds, subject subscriptions, subject quota usage windows, and
/// upgrade callback intents. Strict 3NF (zero JSON blobs), <c>INTEGER</c>
/// <c>0</c>/<c>1</c> booleans with CHECK, app-written UTC ISO-8601 timestamps.
/// Depends on <c>core</c> only; the billing authority is independent of
/// ingestion, flags, and the Platform API feed.
/// </summary>
public sealed class AdminEntitlementSchemaModule : ISchemaModule
{
    public static readonly SchemaModuleId EntitlementsModuleId =
        SchemaModuleId.From(PlainString.From("admin.entitlements"));

    private const string MigrationV1Sql = """
        -- 1. Billing plan tiers (rank is the ordinal; display_name is presentation only)
        CREATE TABLE IF NOT EXISTS billing_plans (
            plan_id       TEXT PRIMARY KEY,
            display_name  TEXT NOT NULL,
            rank          INTEGER NOT NULL UNIQUE CHECK (rank >= 0),
            is_active     INTEGER NOT NULL CHECK (is_active IN (0, 1)),
            row_version   INTEGER NOT NULL DEFAULT 1,
            updated_at_utc TEXT NOT NULL
        );

        -- 2. Per-plan feature grants (3NF: one row per plan×feature)
        CREATE TABLE IF NOT EXISTS plan_feature_entitlements (
            plan_id            TEXT NOT NULL,
            feature_id         TEXT NOT NULL,
            is_included        INTEGER NOT NULL CHECK (is_included IN (0, 1)),
            presentation_mode  TEXT NOT NULL CHECK (presentation_mode IN ('locked_badge', 'interactive_preview', 'blurred_overlay', 'hard_redirect')),
            upgrade_action_key TEXT NULL,
            upgrade_message    TEXT NULL,
            PRIMARY KEY (plan_id, feature_id),
            FOREIGN KEY (plan_id) REFERENCES billing_plans(plan_id) ON DELETE CASCADE
        );

        -- 3. Per-plan quota ceilings per metric
        CREATE TABLE IF NOT EXISTS plan_quota_limits (
            plan_id           TEXT NOT NULL,
            metric_id         TEXT NOT NULL,
            max_limit         INTEGER NOT NULL CHECK (max_limit >= 0),
            window_kind       TEXT NOT NULL CHECK (window_kind IN ('none', 'daily', 'weekly', 'monthly', 'rolling')),
            upgrade_action_key TEXT NULL,
            PRIMARY KEY (plan_id, metric_id),
            FOREIGN KEY (plan_id) REFERENCES billing_plans(plan_id) ON DELETE CASCADE
        );

        -- 4. Per-plan numeric config bounds (nullable surface/source narrow a row's scope)
        CREATE TABLE IF NOT EXISTS plan_config_bounds (
            bound_id          INTEGER PRIMARY KEY AUTOINCREMENT,
            plan_id           TEXT NOT NULL,
            setting_key       TEXT NOT NULL,
            surface           TEXT NULL,
            source_id         TEXT NULL,
            min_value         INTEGER NULL,
            max_value         INTEGER NULL,
            upgrade_action_key TEXT NULL,
            upgrade_message   TEXT NULL,
            CHECK (min_value IS NULL OR max_value IS NULL OR min_value <= max_value),
            FOREIGN KEY (plan_id) REFERENCES billing_plans(plan_id) ON DELETE CASCADE
        );
        -- NULL surface/source collapse to '' so one row per (plan, setting, scope).
        CREATE UNIQUE INDEX IF NOT EXISTS ux_plan_config_bounds_scope
            ON plan_config_bounds (plan_id, setting_key, COALESCE(surface, ''), COALESCE(source_id, ''));

        -- 5. Subject → plan subscription (one active row per subject)
        CREATE TABLE IF NOT EXISTS subject_subscriptions (
            subject_id         TEXT PRIMARY KEY,
            plan_id            TEXT NOT NULL,
            status             TEXT NOT NULL CHECK (status IN ('active', 'trialing', 'past_due', 'canceled', 'expired')),
            expires_at_utc     TEXT NULL,
            external_provider  TEXT NULL,
            external_ref       TEXT NULL,
            row_version        INTEGER NOT NULL DEFAULT 1,
            updated_at_utc     TEXT NOT NULL,
            FOREIGN KEY (plan_id) REFERENCES billing_plans(plan_id)
        );

        -- 6. Subject quota consumption per metering window
        CREATE TABLE IF NOT EXISTS subject_quota_usage (
            subject_id    TEXT NOT NULL,
            metric_id     TEXT NOT NULL,
            window_key    TEXT NOT NULL,
            used_count    INTEGER NOT NULL CHECK (used_count >= 0),
            reset_at_utc  TEXT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (subject_id, metric_id, window_key),
            FOREIGN KEY (subject_id) REFERENCES subject_subscriptions(subject_id) ON DELETE CASCADE
        );

        -- 7. Upgrade CTA intents (audit + callback dedup for RequiresUpgrade/QuotaExceeded)
        CREATE TABLE IF NOT EXISTS upgrade_callback_intents (
            intent_id        TEXT PRIMARY KEY,
            subject_id       TEXT NOT NULL,
            feature_id       TEXT NOT NULL,
            required_plan_id TEXT NULL,
            action_key       TEXT NOT NULL,
            surface          TEXT NOT NULL,
            deciding_soul    TEXT NOT NULL,
            created_at_utc   TEXT NOT NULL,
            FOREIGN KEY (required_plan_id) REFERENCES billing_plans(plan_id)
        );
        CREATE INDEX IF NOT EXISTS ix_upgrade_intents_subject
            ON upgrade_callback_intents (subject_id, created_at_utc);

        -- Seed the canonical plan ladder; operators may add tiers via admin CRUD.
        INSERT OR IGNORE INTO billing_plans (plan_id, display_name, rank, is_active, row_version, updated_at_utc) VALUES
            ('free',        'Free',        0,  1, 1, '1970-01-01T00:00:00.0000000+00:00'),
            ('pro',         'Pro',         10, 1, 1, '1970-01-01T00:00:00.0000000+00:00'),
            ('enterprise',  'Enterprise',  20, 1, 1, '1970-01-01T00:00:00.0000000+00:00');
        """;

    private static readonly Lazy<IReadOnlyList<SchemaMigration>> MigrationsLazy = new(() =>
    [
        new SchemaMigration(
            PositiveInt.From(PlainInt.From(1)),
            NonEmptyString.From(PlainString.From("entitlements_v1_init")),
            NonEmptyString.From(PlainString.From(MigrationV1Sql)),
            EmbeddedSqlLoader.ComputeChecksum(PlainString.From(MigrationV1Sql))),
    ]);

    public SchemaModuleId ModuleId => EntitlementsModuleId;

    public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(1));

    public IReadOnlyList<SchemaModuleId> DependsOn { get; } =
    [
        CoreSchemaCatalog.CoreModuleId,
    ];

    public IReadOnlyList<SchemaMigration> Migrations => MigrationsLazy.Value;

    public NonNegativeInt? DetectLegacyVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'billing_plans';";
        return command.ExecuteScalar() is not null ? NonNegativeInt.From(PlainInt.From(1)) : null;
    }
}
