# ADR-0017 — Winnability Weight Carrier: Typed Table, Hand-Authored Constants, No Gate

| Field          | Value                                                                               |
| -------------- | ----------------------------------------------------------------------------------- |
| Status         | Accepted                                                                            |
| Date           | 2026-12-11                                                                          |
| Deciders       | Owner delegated the call ("do the best choices, I trust you", close-topics session) |
| Technical area | Analysis, v4 winnability index (R4 / D17 / D44)                                     |
| Supersedes     | Clarifies D44 (does not overturn it)                                                |
| Superseded by  | —                                                                                   |
| Version        | 1.0.4.dev122                                                                        |

## Question the work asked

§9.2 item 10 of the v4 record found a live contradiction: decision **D44**
ruled weights are "plain
constants in the source module — no declarative table, no ParserTests floor,
not user-editable, not a
shipped JSON", while the approved implementation plan put them in a

### declarative per-source table

(`WinnabilityProfileTable` on `ISourceDescriptor`, mirroring
`FieldProfileTable`) plus a planned
`G-weights` gate. Both cannot be true, and Phase 7 (authoring the weight
tables) was blocked on the
owner's answer.

## Context

The typed shape already landed ahead of the ruling: `WinFactorData` /
`WinFactorEntry` /
`WinnabilityProfileTable` exist in
`capabilities/.../Core/Analysis/Winnability/`, `WinnabilityEngine`
consumes the table unchanged for any source, and
`ISourceDescriptor.Winnability` defaults to `null`.
No source supplies a table yet, so nothing user-visible depends on either shape
today. The gate was
never written — the "no gate" half of D44 is already true in code.

What D44 was actually protecting against: weights that drift silently, get
tuned by whoever touches
the file last, ship as editable configuration, or acquire a false precision the
data cannot support.
What the plan was actually protecting: per-source weight sets without a
source-id branch in shared
code, and a mechanical shape the engine can consume uniformly.

## Options considered

- **Pure D44 — delete the table, weights as `const` fields consumed by a
  source-id switch.** Rejected:
  it reintroduces exactly the branch-per-source the descriptor pattern exists
  to prevent, and the
  engine would need source-specific call sites.
- **Pure plan — declarative table plus a `G-weights` ParserTests gate.**
  Rejected: D44 already
  accepted, knowingly, the risk of ungated hand-authored numbers; a gate that
  asserts *shape* (every
  factor present, weights positive, sum sane) is defensible, but a gate on
  *values* is the thing D44
  refused — the numbers are argued, not measured, and a floor would freeze
  arguments into law.
- **Middle — typed table as the mechanical carrier, values authored as named
  constants in each source
  module, no value gate.** Chosen.

## Decision

1. `WinnabilityProfileTable` on `ISourceDescriptor` **is** the carrier. It is
   pure data, fully typed,
   and mirrors the `FieldProfileTable` precedent already in the codebase.
2. Weight **values** are hand-authored named constants in each source module
   (for example
   `MostaqlWinnabilityWeights`), surfaced through the table. They are
   `const`-grade literals in code —
   not user-editable, not shipped JSON, not fetched, not fitted.
3. **No ParserTests gate asserts weight values.** A shape check (table present,
   keys unique, weights
   finite and positive) is permitted when tables land; nothing pins the
   numbers.
4. The "experiment" D44 deferred is defined minimally: initial weights are
   argued constants with
   recorded rationale in the module; they are revisited when real outcome data
   exists — specifically
   when bidder win/loss rows (R3) can be joined against scores to see whether
   the ordering predicts
   outcomes. Until then every weight is a labelled guess, and the UI must keep
   saying the index is
   relative, not a probability (R4.1/D15).

## Consequences

- Phase 7 unblocks: sources author `const` weight sets and hand the engine a
  `WinnabilityProfileTable`.
- D44's substance survives: no gate on values, no user-facing tuning, no
  shipped configuration.
- The plan's shape survives: one engine, per-source data, no source-id
  branching in shared code.
- Honest cost: until outcome data exists, the index is a argued ordering. That
  was already true; this
  decision only stops pretending otherwise by refusing to freeze the numbers in
  a gate.

## Reversal boundary

Reverting means deleting
`WinnabilityProfileTable`/`WinFactorData`/`WinFactorEntry`, rewiring
`WinnabilityEngine.Score` to take per-source constants directly, and removing
`ISourceDescriptor.Winnability`. Cheap today (no source populates it);
expensive after Phase 7 lands
real tables.
