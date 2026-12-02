# Engine backlog review fixer

## Goal
Fix verified finding 5 in `PollService`: discarded backlog/summary persistence results could commit a project without a durable recovery row.

## Changes
- `PollService` now checks both `AddToBacklogAsync` and `InsertSummaryAsync` results before enqueueing.
- Backlog failure returns/logs the database error without inserting a summary or enqueueing.
- Summary failure returns/logs the database error while leaving the already-durable backlog row intact.
- Enqueue exceptions and cancellation release the in-flight marker; the marker transfers to the worker only after the queue accepts the item.
- Added focused SQLite-backed regression tests for backlog failure, summary failure, enqueue failure, and cancellation.

## Files
- `src/MostaqlK.Engine/Services/Pipeline/PollService.cs`
- `tests/MostaqlK.Engine.Tests/BacklogPersistenceTests.cs`
- `.repertoire/agents/engine-backlog-review-fixer.md`

## Decisions
- Abort the current poll on the first persistence error so the failure cannot be reported as a successful scan.
- Never remove or fail a backlog row after it has been persisted; restart recovery remains responsible for that work.
- Reuse the existing `PollService`, `InFlightTracker`, `DiscoveryQueue`, and `IProjectRepository` contracts without introducing new units.

## Verification
- Focused backlog tests: 4 passed.
- Full Engine test project: 27 passed, 0 failed.
- `git diff --check` for `PollService.cs`: clean.
- Skills used: `fix`; `code-review-and-quality` workflow.
