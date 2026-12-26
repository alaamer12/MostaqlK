# ADR-0017 — Unused Admin Dependencies Removed

| Field          | Value                                                                                             |
| -------------- | ------------------------------------------------------------------------------------------------- |
| Status         | Accepted                                                                                          |
| Date           | 2026-11-30                                                                                        |
| Deciders       | Agent, under the brief's §1 authority to refactor; imported requirement docs named these packages |
| Technical area | Dependency management, supply chain, deployment weight                                            |
| Supersedes     | —                                                                                                 |
| Superseded by  | —                                                                                                 |
| Version        | 1.0.4.dev100 / build 105                                                                          |

## Question the work asked

Should the Admin keep shipping packages that no code path uses just because an
imported requirement document listed them?

## Context

`src/MostaqlK.Admin/MostaqlK.Admin.csproj` referenced `Humanizer.Core.ar`,
`TimeZoneConverter` and
`ZiggyCreatures.FusionCache`. A grep across `src/MostaqlK.Admin` and
`src/MostaqlK.Engine` for their
namespaces and entry points (`Humanizer`, `TZConvert`, `TimeZoneConverter`,
`FusionCache`) returns
nothing: no `using`, no DI registration, no type. The requirement text expects
IANA-aware reporting
(`AT TIME ZONE 'Africa/Cairo'`) via DuckDB 2.0's ICU extension; what the Admin
actually ships is a UTC
first-observation heatmap whose own analytics limits and page definition state
that it is operational
discovery timing, not source posting time — see `DashboardPageReader` and
ADR-0010. So the packages
would have been carried to support a feature that is deliberately not present.

## Options considered

- **Keep them "for later".** Rejected: three more maintained suppliers in the
  restore graph, three more
  entries in the vulnerability audit, native-agnostic weight in the container
  image, and a reader of
  `csproj` would conclude the app does DST-aware reporting when it does not.
- **Implement IANA bucketing to justify `TimeZoneConverter`.** Rejected for
  this delivery: it changes
  analytics semantics (source posting time is not stored; see the
  `discovered_at` limit already surfaced
  in the UI) and would be a feature decision, not a dependency cleanup.
- **Remove the references and state the deviation.** Chosen.

## Decision

Drop `Humanizer.Core.ar`, `TimeZoneConverter` and `ZiggyCreatures.FusionCache`
from the Admin project.
Timezone handling stays `TimeZoneInfo`/UTC in BCL and SQL; caching stays
whatever the services already
do (the projection and memory governor), with no cache abstraction added for a
feature that has none.

## Consequences

- The vulnerability audit and the restore graph get three fewer third-party
  nodes; the container image
  loses their assemblies.
- `docs/requirements/.../mostaqlk_admin_tech_stack.md` no longer matches the
  delivered package list. The
  imported requirement files are left as received; this ADR plus the delivery
  report are where the
  deviation is recorded.
- If DST-aware reporting is wanted later, it needs source publication time in
  the authoritative schema
  first — a data-model change (ADR-0007 territory), not the addition of this
  package.

## Reversal boundary

Re-adding any of the three is a one-line `PackageReference` change, but it must
come with the code path
that uses it; adding them back "because the requirement doc says so" is the
state this ADR removes.
