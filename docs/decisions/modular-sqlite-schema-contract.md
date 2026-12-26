# Decision record — Modular SQLite Schema Contract and Repository Ownership

- date: 2026-12-07 · commit: b9c5771 · app-version: maui 1.0.4.dev121 / admin
  1.0.2
- decided by: engineering architecture update · status: active · supersedes /
  superseded by: none

## Decision

We standardize SQLite schema evolution on composable `ISchemaModule` graphs
executed by `SchemaMigrationRunner` (`CoreSchemaModule` →
`AdminIngestionSchemaModule` → `AdminAnalyticsSchemaModule`), centralize shared
`core` table metadata in `CoreSchemaCatalog`, replace legacy `project_bids`
with `project_bid_observations`, and unify repository writes around
`DbWriteContext` and explicit `WritePolicies`.

### Context

- **Question:** How should Core (MAUI + Engine) and Admin hosts extend and
  write to the shared SQLite schema without duplicated DDL, legacy table drift
  (`project_bids`), or raw-SQL repository bypasses?
- Before this change, `Core` used `PRAGMA user_version` (v10) while `Admin`
  layered ad-hoc DDL (`AdminSchemaInstaller`, `IngestionSchema`,
  `AnalyticsPersistenceSchema`) that duplicated `projects` column lists,
  `group_concat` skill/asset SQL, and snapshot trigger definitions, and omitted
  6 `core` columns (`client_meta`, `project_type`, `renewal_period`,
  `executor_name`, `enrichment_error`, `enrichment_error_at`) from
  `project_snapshots` and DuckDB `projection_projects`.
- Additionally, Engine repositories lacked an ambient `DbWriteContext` and
  write-policy parameters (`InsertIfMissing` vs `UpsertMutableFields`,
  `OverwriteStatus` vs `PreserveExistingStatus`, `PreserveDisplayName` vs
  `PreferIncomingDisplayName`), encouraging hosts to issue raw SQL writes
  directly.

### Options considered

- **Keep monolithic host-side SQL scripts and raw SQL upserts** — avoids
  refactoring migration runners, but perpetuates `project_snapshots` / `core`
  column drift and duplicate `group_concat` queries across SQLite and DuckDB.
- **Move all operational tables to EF Core migrations** — incompatible with
  existing raw `Microsoft.Data.Sqlite`/Dapper lease updates, FTS5 virtual
  tables, and trigger/backfill steps (and conflicts with `ADR-0007`).
- **Composable `ISchemaModule` + `CoreSchemaCatalog` +
  `DbWriteContext`/`WritePolicies` (chosen)** — keeps raw SQLite/Dapper
  performance and `PRAGMA user_version` compatibility while giving each host
  clean additive module boundaries and one schema/repository truth.

### Rationale

`ISchemaModule` + `SchemaMigrationRunner` resolves module dependencies via
topological sort, tracks applied steps and SHA-256 checksums
(`EmbeddedSqlLoader`) in `schema_module_migrations`, enforces
`PRAGMA foreign_keys = ON`, and imports legacy `PRAGMA user_version`
(`CoreSchemaModule`), `admin_schema_migrations` (`AdminIngestionSchemaModule`
v5), and `analytics_outbox_backfill` (`AdminAnalyticsSchemaModule` v1) stamps
seamlessly. `CoreSchemaCatalog` provides one definition for `ProjectsColumns`,
`OwnersPrimaryKeyColumns`, `SkillsAggregateSql`, and `AssetsAggregateSql`,
eliminating trigger/projection drift.

Trade-off accepted: introducing `schema_module_migrations` alongside legacy
`PRAGMA user_version` / `admin_schema_migrations` sync adds a thin
compatibility bridge during the transition, while `AdminIngestionStore.cs` now
routes all Core table writes through Engine repositories inside
`DbWriteContext` and records historical bids in `project_bid_observations`.

### Consequences

- Fresh databases and upgrades run through
  `SqliteConnectionFactory.EnsureSchema` / `AdminDatabaseMigrator.InstallAsync`
  with fail-fast cycle, missing-dependency, and downgrade checks.
- Legacy `project_bids` rows migrate losslessly into `project_bid_observations`
  (`bidder_key` → `performer_key`, safe numeric cast to `bid_amount`,
  `bid_days` → `delivered_days`, `observed_at` → `observed_at_utc`) before
  dropping `project_bids`.
- Engine repositories (`ProjectRepository`, `OwnerRepository`,
  `PerformerRepository`, `ProjectBidderRepository`, `AssetRepository`) retain
  backward-compatible parameter signatures for MAUI while exposing
  `DbWriteContext` and `WritePolicies` overloads for caller-managed
  transactions.
- Verification relies on `SchemaModuleTests`
  (`apps/admin/tests/MostaqlK.Engine.Tests/SchemaModuleTests.cs`),
  `SchemaMigrationTests`
  (`apps/admin/tests/MostaqlK.Admin.Tests/SchemaMigrationTests.cs`), and
  mechanical drift gates in `apps/admin/tools/ParserTests` (`SchemaParityGate`,
  `RepositoryOwnershipGate`, `BugfreeLayerAndGuardGate`, `FeatureFlagGate`).

### Reversal boundary

- Schema module boundaries are isolated behind `ISchemaModule`,
  `SchemaMigrationRunner`, and `AdminDatabaseMigrator`; collapsing back to
  single-script installation only touches `Infrastructure/Database/Schema/` and
  `apps/admin/src/MostaqlK.Admin/Persistence/`.
- `DbWriteContext` and `WritePolicies` are additive overloads on `I*Repository`
  interfaces; reversing them does not alter database layout or existing
  single-operation callers.
