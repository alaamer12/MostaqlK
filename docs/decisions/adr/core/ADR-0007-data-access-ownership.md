# ADR-0007 — Data Access and Migration Ownership

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Persistence, migrations, dependencies                               |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Use EF Core 10 with SQLite only for ASP.NET Core Identity in a dedicated
`identity.db`. Use Microsoft.Data.Sqlite plus Dapper for all operational Admin
tables in `admin_live.db`, with an explicit `PRAGMA user_version` migration
runner. Use DuckDB.NET.Data.Full only behind an analytics projection service.
No ORM owns another subsystem's schema.

## Context

The imported tech stack mentions EF Core for Identity/schema migrations and
Dapper for analytical/bulk ingestion, but does not define migration ownership.
The current application already uses raw Microsoft.Data.Sqlite and
`PRAGMA user_version`. Letting EF migrations and a Dapper runner mutate the
same file under different version systems would make upgrades difficult to
reason about and recover.

## Options considered

- **Put Identity and operational tables in one SQLite file with two migration
  systems.** This reduces file count but couples schema upgrades and backup
  semantics. It was rejected.
- **Use EF Core for all operational data.** This would replace working raw-SQL
  patterns and complicate lease `UPDATE ... RETURNING`, bulk operations, and
  source-aware queries. It was rejected.
- **Separate Identity storage and assign one migration owner per store.** This
  adds one small file but makes each schema independently testable and
  recoverable. This is the chosen option.

## Rationale

Identity has a stable EF model and migration ecosystem. Operational ingestion
needs explicit transactions, raw SQL, keyset pagination, and lease fencing.
DuckDB is a projection and should never own migrations for OLTP data.

## Consequences

- `/data` contains `identity.db`, `admin_live.db`, `analytics.duckdb`,
  `settings.json`, `keys/`, and `archive/`.
- Identity migrations run through `IdentityDbContext`. The Admin operational
  database has one owner, `AdminDatabaseMigrator`, which invokes the shared
  base operational schema definition and then applies ordered Admin
  ingestion/operational migrations under one `admin_schema_migrations` history.
  The desktop retains its `PRAGMA user_version` runner; Admin connections
  disable automatic desktop migration.
- SQLite connections use WAL, a bounded cache, busy timeout, and foreign keys.
  Connections are opened per operation or drawn from a small bounded pool;
  there is no unbounded connection cache.
- DuckDB access is serialized through one owned connection and a bounded async
  gate. Memory and thread limits are set before opening the file.
- Repository methods use parameterized SQL and keyset pagination with a maximum
  page size of 100.
- Tests use temporary database files and never a developer's desktop database.

## Reversal boundary

Identity can later move to another provider by changing its DbContext and
migrations. Operational storage can change only behind repository contracts and
a new migration decision. DuckDB remains replaceable because it is not
authoritative.
