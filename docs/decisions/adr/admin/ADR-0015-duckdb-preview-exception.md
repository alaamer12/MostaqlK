# ADR-0015 — DuckDB Preview Package Exception

| Field          | Value                                                                                                   |
| -------------- | ------------------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                                |
| Date           | 2026-11-30                                                                                              |
| Deciders       | Owner explicitly selected the tested preview pin; implementation agent records the production exception |
| Technical area | Dependency management, analytics runtime                                                                |
| Supersedes     | —                                                                                                       |
| Superseded by  | —                                                                                                       |

## Decision

Keep `DuckDB.NET.Data.Full` pinned to `2.0.1-preview.1` for this delivery.
Treat the exact managed package and its native runtime as a reviewed production
dependency: no floating versions, no transitive upgrades, vulnerability
scanning on every release gate, Parquet/CSV readback tests, and Linux-targeted
publish verification.

## Context

The repository's general C# conventions prohibit preview packages in
production. The owner explicitly resolved that conflict by choosing the tested
preview pin after compatibility testing. No approved stable package currently
provides the required DuckDB behavior and API surface for this implementation.

## Options considered

- **Move to an unverified stable package.** This would reduce preview risk but
  invalidate the tested API/native behavior and require a new compatibility
  cycle. Rejected for this delivery.
- **Replace DuckDB with a different analytical engine.** This would contradict
  the approved architecture and export/archive requirements. Rejected.
- **Pin the preview formally and constrain verification.** This preserves the
  tested behavior while making the exception explicit and reversible. Chosen.

## Consequences

- `MostaqlK.Admin.csproj` remains pinned to `2.0.1-preview.1`.
- Release gates must run package vulnerability auditing, real DuckDB
  integration tests, Parquet write/readback tests, and Linux-targeted
  publishing.
- Any upgrade requires a new decision record and a full
  analytics/archive/export regression run.
- The final delivery report must identify the preview dependency as an accepted
  risk, not hide it behind a general production-readiness claim.

## Reversal boundary

Replace the package only after an approved stable version passes the same SQL,
native loading, Parquet, archive, memory, and Linux deployment tests.
