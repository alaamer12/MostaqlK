# Admin persistence review fixer

- Agent: `admin-persistence-review-fixer`
- Worktree: `D:\.Private\MostaqlK-Canary-Blazor`
- Scope: findings (8) and (14) from `admin-security-analytics-reviewer.md`

## Goal

Harden Admin settings persistence so failed saves cannot diverge memory from disk, and make the Admin operational schema installation transactional, ordered, versioned, idempotent, and downgrade-safe.

## Actions

- `JsonSettingsRepository` now builds a candidate dictionary without mutating the committed in-memory state.
- Settings are serialized to a unique same-directory temp file, written with `FileOptions.WriteThrough`, flushed with `Flush(flushToDisk: true)`, atomically moved over the target, and only then published to `_values`.
- Temp cleanup is best-effort and cannot turn a successful replace into a reported failure. Existing locking, corrupt-file refusal, and source/global fallback semantics remain unchanged.
- `AdminSchemaInstaller` now has an ordered migration list and applies pending migrations plus migration-history rows inside one explicit SQLite transaction.
- Added a newer-schema guard and idempotent re-run behavior.
- Added regression tests for failed temp writes, failed atomic replacement, source/global fallback after failure, later-save isolation, idempotent migration, rollback/retry, newer-schema rejection, and confirmation that ingestion tables are not duplicated.

## Files touched

- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\JsonSettingsRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\src\MostaqlK.Admin\Persistence\AdminSchemaInstaller.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\SettingsPersistenceTests.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\tests\MostaqlK.Admin.Tests\SchemaMigrationTests.cs`

## Decisions

- Admin operational migrations use `admin_operational_schema_migrations`, not `admin_schema_migrations`. The latter is owned by `IngestionSchema`; sharing its single version sequence would make either installer reject the other's database.
- `PRAGMA user_version` was not reused because `SqliteConnectionFactory` already owns that value for the Engine desktop schema in the same database file.
- Migration DDL contains only the six existing Admin operational tables/indexes owned by `AdminSchemaInstaller`; no ingestion tables were copied.

## Verification

- Read the mandatory base/V1 steering indexes, `docs/UNITS.md` in full, ADR-0003, ADR-0004, ADR-0007, and the security/analytics review.
- Used the available `fix` skill and read `.junie/skills/code-review-and-quality/SKILL.md` in full. The requested `.cursor/skills/` copies are absent from this worktree.
- Isolated regression run linking the two production files and two new test files: **6 passed, 0 failed**.
- The normal Admin test project currently cannot compile because of concurrent, out-of-scope edits in `Login.razor`, Analytics, `AdminAuditService`, and `Program.cs`. Focused and full Admin suite execution was therefore blocked; no out-of-scope files were modified.
- Whitespace/conflict-marker checks on the four owned files passed.
