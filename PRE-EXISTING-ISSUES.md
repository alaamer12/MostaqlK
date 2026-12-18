# Pre-Existing Issues — Audit Findings (ivory-colossus)

> **Status:** handoff record for the wave coordinator. Every item below was found by the
> post-wave deep audit (2026-12-18) and verified to **predate this session's commits**
> (`e5051a3` … `c4df025`). None of them were introduced by the mobile-parity wave work;
> they are recorded here so they are not lost at merge.

## 1. Legacy `apps/maui/` host project still on disk

- **Evidence:** `apps/maui/MostaqlK.csproj` exists and still targets
  `net10.0-android;net10.0-ios;net10.0-maccatalyst;net10.0-windows10.0.19041.0` —
  duplicating the post-split `apps/desktop` + `apps/mobile` projects.
- **Why it is wrong:** `docs/decisions/repository-topology.md` states the legacy
  `apps/maui/MostaqlK.csproj` must not exist after the desktop/mobile host split.
- **Risk of leaving it:** a stale slnx entry or tooling could silently build the wrong
  project; version numbers inside it can drift from the real declaration homes.
- **Suggested fix:** confirm nothing references it (`MostaqlK.slnx`, scripts, CI), then
  delete the file — owner decision required (deletion was not performed by the wave agent).

## 2. `apps/maui/` path references across the documentation corpus

- **Evidence:** `apps/maui/` is referenced in at least 10 files under `docs/`
  (e.g. `docs/architecture/accessibility-architecture.md`,
  `cross-platform-architecture.md`, `error-architecture.md`, `gates-architecture.md`,
  `language-conventions.md`, `media-architecture.md`,
  `mostaqlk-evolution-and-architecture-journey.md`,
  `single-ground-architecture-blueprint.md`, `docs/architecture/testing/index.md`,
  `test-architecture-program.md`). The directory now contains only the legacy
  `MostaqlK.csproj`; `apps/maui/UI/` does not exist.
- **What was already fixed in this wave:** the *current-state* surfaces —
  `docs/index.md` version matrix and `docs/reference/sync-blocks.md` — were synced to
  `apps/desktop/`, `apps/mobile/`, and `packages/MostaqlK.Maui.Shared/UI/`
  (commit `c4df025`).
- **What remains:** the architecture/evolution docs still describe the pre-split layout.
  These are historical/design documents; a full path reconciliation is a separate
  corpus-wide pass, not a per-wave edit.

## 3. Orphaned `mobile-dev1` section removed from the desktop changelog

- **Evidence:** `apps/desktop/CHANGELOG.md` carried an `[Unreleased — Mobile]`
  `0.1.0.dev1` section (a migration leftover from commit `8f6b25b`) duplicating
  `apps/mobile/CHANGELOG.md`.
- **Resolution:** already fixed in commit `c4df025` — recorded here for completeness.

## 4. Device-unverified platform code shipped by the wave (verification debt, not a defect)

These are **not pre-existing bugs** — they are honest limitations of code this wave
added, listed so the coordinator does not lose them:

- **iOS background polling** (`BgAppRefresh`, W2-C): `BGAppRefreshTask` cadence is
  system-controlled (~a few times per day) and stops after force-quit — an iOS platform
  limit, documented in code and `mobile-requirements.md`. Needs a real-device check.
- **Android `AndroidWebViewTokenMint`** (pre-existing, FR-08.5): wired but never run on a
  physical device; iOS intentionally falls back to `UnavailableTokenMint` and the WAF
  settings row is now hidden there (W3-B).
- **`[ModuleInitializer]` BGTask registration** (W2-C): architecturally sound (runs
  before launch completes, satisfies Apple's early-registration window) but should be
  sanity-checked against a real iOS build.

## Audit coverage note

The deep audit covered all session commits `e5051a3`, `bb9913b`, `1f89aff`, `2aa48a5`,
`d2be3ff`, `c448647`, `b2a6b41`, `eeeee27`, `c4df025` with three read-only subagents
(settings / feed-UX / background+bookkeeping). All code findings came back clean; the
only actionable output was the doc drift fixed in `c4df025` plus the items above.
