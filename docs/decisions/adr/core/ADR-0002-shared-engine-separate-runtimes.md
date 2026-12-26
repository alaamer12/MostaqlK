# ADR-0002 — Shared Engine, Separate Desktop and Admin Runtimes

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Architecture, deployment, data ownership                            |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Build `MostaqlK.Engine` as a platform-neutral class library and reference it
from two independent executables: the existing MAUI desktop application and a
new ASP.NET Core Blazor Admin application. The desktop keeps `mostaqlk.db` and
its write-once project policy. The Admin keeps `admin_live.db`,
`analytics.duckdb`, its settings, keys, and archives under its own `/data`
volume. Neither runtime opens or migrates the other's database.

## Context

The imported refactoring plan asks for Engine extraction, while the current
repository is one multi-target MAUI project. The Admin requirements
additionally require lifecycle snapshots, re-polling, DuckDB, Parquet,
Identity, and Linux deployment. Those requirements conflict with the shipped
desktop's local store-and-forget contract if both are forced into one process
or database.

The verified baseline is canary commit
`e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`, application version `1.0.4.dev85`.
`SourceProjectId`, `ISourceDescriptor`, source modules, parsers, and pipeline
abstractions are already source-aware. `AppPaths`, MAUI preferences, native
notifications, and Windows lifecycle code are not web-runtime code.

## Options considered

- **Embed Blazor pages in the MAUI application.** This preserves one process
  but couples Linux hosting, Identity, DuckDB, and background web jobs to a
  desktop UI runtime. It cannot satisfy the Railway deployment target without a
  second hosting model anyway.
- **Run the Admin directly against the desktop database.** This appears to
  reduce storage work, but it breaks write-once semantics, mixes incompatible
  schemas and migration owners, and risks a user's local data. It was rejected.
- **Share Engine source, isolate processes and data.** This duplicates some
  runtime adapters and storage, but preserves desktop behavior, gives the Admin
  the lifecycle model it needs, and keeps one source-neutral domain vocabulary.
  This is the chosen option.

## Rationale

The Admin is a new operational product, not a remote view of one user's desktop
feed. Separate data ownership makes lifecycle updates, backups, retention, and
production testing safe. A shared Engine prevents Mostaql parsing and source
contracts from diverging between runtimes.

The accepted cost is an explicit adapter layer and a staged extraction. The
first extraction gate must prove the existing ParserTests, CrashPathTests,
Windows build, and desktop behavior before Admin implementation depends on
moved code.

## Consequences

- `MostaqlK.Engine` owns source identity, descriptors, models, parsing, HTTP
  policy contracts, and reusable pipeline algorithms that have no MAUI
  dependency.
- Desktop-only preferences, filesystem paths, secret protection, notifications,
  dispatchers, and window lifecycle remain adapters in the MAUI project.
- Admin-only lifecycle persistence, scheduling, analytics, Identity, exports,
  and operational commands live in `MostaqlK.Admin` or dedicated infrastructure
  projects.
- No synchronization or import from a desktop database is included in this
  decision. Any future import must be an explicit, read-only, user-authorized
  migration.
- Both executables may register Mostaql and Nafezly, but each uses independent
  settings, cookies, rate budgets, and databases.

## Reversal boundary

The composition roots and Engine interfaces isolate this choice. A future
unified process would replace the desktop and Admin adapters, but merging their
data would still require a separate migration decision because their schemas
and lifecycle policies intentionally differ.
