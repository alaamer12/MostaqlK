# MAUI Split Leftover Cleanup — Decisions (2026-12-18)

> Decision record for the four owner-flagged leftovers surfaced by the
> `pewter-neumann` mobile-parity
> wave deep-audit. Each entry states the question, the decision, the evidence,
> and where it landed.

## Context

The `desktop-mobile-host-split` ADR split the monolithic `apps/maui` host into
`apps/desktop`,
`apps/mobile`, and `packages/MostaqlK.Maui.Shared`. A docs sweep repaired ~70
stale `apps/maui/`
path references across living docs, deliberately skipping historical records.
Four items survived
that sweep because each needed an owner call, not a mechanical fix. The owner
delegated the calls
("choose the best decisions, document them, fix everything"); this file is that
record.

## D1 — Orphan `apps/maui/MostaqlK.csproj`: DELETE

- **Question:** the file still existed after the split — transitional artifact
  or intentional keep?
- **Evidence:** not referenced by `MostaqlK.slnx`, CI workflows,
  `tools/quality-gate.ps1`, or any
  script; it was the only file left under `apps/maui/`; the host-split ADR
  states the legacy project
  "must not exist"; it carried a stale `1.0.4.dev122` desktop version triple.
- **Decision:** deleted (`git rm`), directory removed. Any future need for a
  monolith build would
  be a new decision, not a resurrection of a stale file.

## D2 — `docs/decisions/states.md` false ADR-path claim: CORRECT

- **Question:** the ledger claimed ADRs live in per-app `adr/` dirs including a
  nonexistent
  `apps/maui/docs/adr/`.
- **Evidence:** the real tree is the unified
  `docs/decisions/adr/{core,maui,admin,web}/`.
- **Decision:** rewrote the bullet to name the actual locations. Ledger history
  is preserved; only
  the false path claim was corrected.

## D3 — `docs/units/maui.md` dead `v3_parity.py` reference: REMOVE

- **Question:** the `SettingsRow`/`SettingsShapesPage` rows cited
  `apps/maui/tools/v3_parity.py --shapes`, a tool that no longer exists (the
  surviving
  `tools/parity/parity_audit.py` is a data-parity auditor with no `--shapes`
  flag).
- **Decision:** dropped the dead tool invocation from the row; the
  `SettingsShapesPage` gallery and
  its `--parity-shape=`/`--parity-state=` flags remain the stated proof
  mechanism.

## D4 — `cross-platform-architecture.md` "current-state audit gap" bullet: CLOSE

- **Question:** the bullet described the pre-split monolith as current state
  ("Today
  `apps/maui/MostaqlK.csproj` compiles…"), which became false once the split
  landed.
- **Decision:** rewritten as a **closed** baseline record — past tense, names
  the four defects the
  split resolved, and links back to D1 for the orphan deletion. The baseline
  description is kept
  because it documents what the split was fixing; only the tense and status
  changed.

## What was deliberately NOT touched

- Historical records that mention `apps/maui/` in past tense (postmortems,
  changelog history, ADR
  decision prose, `TopologyBoundaryGate` assertions) — they describe the past
  accurately.
- W0-C OS notifications (FR-07.2/07.3) — a separate wave task, untouched by
  design.
