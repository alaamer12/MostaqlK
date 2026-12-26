# ADR-0019 — Winnability Weight Values: Authored Per Factor at Implementation Time

| Field          | Value                                                                               |
| -------------- | ----------------------------------------------------------------------------------- |
| Status         | Accepted                                                                            |
| Date           | 2026-12-11                                                                          |
| Deciders       | Owner delegated the call ("do the best choices, I trust you", close-topics session) |
| Technical area | Analysis, v4 winnability index (R4.3 / R4.7 / D17 / D44 / ADR-0017)                 |
| Supersedes     | Defines the "experiment" R4.7 deferred without defining (§9.2 item 3)               |
| Superseded by  | —                                                                                   |
| Version        | 1.0.4.dev122                                                                        |

## Question the work asked

ADR-0017 settled *where* weights live (hand-authored constants surfaced through
`WinnabilityProfileTable` on `ISourceDescriptor`, no value gate). It did not
settle *when and how the
numbers themselves get chosen*. R4.7 still says "weight values are deferred to
a later experiment"
and §9.2 item 3 records that the experiment "is deferred rather than defined".
Phase 7 needs an
answer: does someone sit down and author ~26 weights per source up front, or do
the numbers arrive
with the code they weight?

## Context

The factor inventory (§6) lists ~26 candidate factors across groups A–E, and
their evidence levels
are wildly uneven: some are `real-fixture` proven, some `session-gated`, some
`INFERRED`, and several
are explicitly `Not available`, `UNKNOWN`, or `false on both sources` (B2, C5,
D3, D4, parts of E).
Meanwhile the engine skeleton is honest about its own emptiness:
`WinnabilityEngine.Evaluate`
returns zero for every factor, no code produces a `WinnableProject`, and no
source supplies a
`Winnability` table. Authoring weight numbers today would produce constants
attached to sub-score
shapes that do not exist, over `FieldKey` inputs nothing emits — numbers a
reader cannot check
against anything.

D44's discipline is the constraint that matters: hand-authored, per-source,
never fitted, never
user-editable. It does not say *when* a weight may be written; it says what
kind of object it is.

## Options considered

- **Author the full weight table now, up front.** Rejected: every weight would
  be argued twice —
  once for the factor's shape (which does not exist yet) and once for its
  relative size. The two
  guesses would be made in separate commits by the same author with no way to
  check them against
  each other, and factors whose inputs can never exist (D4 «does not exist», B2
  «not available»)
  would carry dead numbers forever.
- **Leave values deferred until the "experiment" happens.** Rejected: the
  experiment has no defined
  trigger beyond ADR-0017's "when R3 bidder outcomes can be joined against
  scores" — that is a
  *revision* trigger for existing weights, not an *authoring* trigger. Read
  literally, the score
  could never ship, because the join needs scores to exist first. Circular.
- **Author each weight in the same change that lands its factor's `Evaluate`
  shape.** Chosen.

## Decision

1. **A weight is authored per factor, in the source module, in the same change
   that implements that
   factor's sub-score shape.** No standalone weight table lands before the
   shapes it weights. The
   table entry and its `Evaluate` branch are one commit, so the number and the
   thing it scales are
   reviewed together.
2. **Each weight carries its rationale in a comment beside the constant**,
   citing the factor's §6
   evidence level (`real-fixture`, `session-gated`, `INFERRED`,
   `not available`) and, for relative
   sizing, which competing factors it is being balanced against. The comment is
   the "argued, not
   measured" label made inspectable — D44's honesty requirement applied per
   number.
3. **Weights are relative, not absolute.** The engine renormalises over
   whichever factors are usable
   (R4.4/D18), so authors choose ratios inside a source's table; the table need
   not sum to 1. This is
   already how `WinFactorData.Weight` is consumed —
   `normalizedWeight = Weight / totalUsableWeight`.
4. **Per-source tables differ wherever evidence differs** (R4.3/D17). A factor
   that is anonymous on
   Mostaql but session-gated on Nafezly gets its own weight — or a different
   `RequiredFields` set —
   per source; the shared engine never sees the difference.
5. **Factors with no possible input get no weight.** §6 rows marked
   `Not available`, `UNKNOWN`, or
   "does not exist" (B2, C5, D3, D4, and the blocked parts of E) are not
   authored until their input
   exists; `RequiredFields` absence already renormalises them away, and a
   weight for a field nothing
   produces is dead data that flatters coverage.
6. **Revision trigger, unchanged from ADR-0017:** when R3 bidder win/loss rows
   can be joined against
   computed scores, the argued constants get revisited against observed
   ordering. Until then the
   shipped index keeps its "relative, not a probability" framing (R4.1/D15) and
   the details-page
   breakdown shows per-factor contributions so a bad weight is *visible*, not
   silent.

## Consequences

- Phase 7 is unblocked incrementally: the first factor group (e.g. the
  competition sub-score once
  rival rows exist, or the fit factors whose fields already parse) can ship
  with its weights, and
  the feed pill follows once coverage is meaningful — rather than waiting for
  all ~26 factors.
- Weight "experiments" become code reviews of commented constants, not a
  separate research phase.
  The cost: a successor changing a weight must also re-argue it in the comment,
  or the rationale
  rots — accepted, because D44 already chose argued-over-measured.
- The score can legitimately ship at low coverage on a sparse source; F1's
  coverage display is what
  keeps that honest (R4.4).

## Reversal boundary

Reversing this ADR means choosing a different authoring protocol (e.g. a single
up-front table, or a
value gate) — that is a new ADR. Changing an individual weight's *value* is an
ordinary code change
and needs no record; that is the point of argued constants.
