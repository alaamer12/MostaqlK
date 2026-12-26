# ADR 0002 — Domain Schema, Migrations, and Generated Types

Status: Accepted. Date: 2026-11-27.

## Context

The product needs real learner progress/bookmarks/preferences, staff-managed
lessons/taxonomy/releases, contact persistence, secure publication state, and
repeatable deployments. Mockup arrays are not a production data model.
PocketBase 0.40.6 is required, and collection types must not be manually
duplicated.

## Decision

1. Model the collections in `docs/requirements/data-model.md`: separate
   learner/staff auth; platforms; two-level taxonomy; experience levels;
   lessons/chapters; preferences/activity/bookmarks; releases/artifacts;
   contact messages.
2. Use ordered JavaScript migrations as the only schema source of truth.
3. Keep schema and canonical seed content in version-controlled migrations.
   Seed idempotently by unique business keys.
4. Enforce ownership/publication in PocketBase collection rules and repeat
   those filters in repositories.
5. Use unique constraints for one preference row per learner and one
   activity/bookmark row per learner/lesson.
6. Validate cross-row rules in Actions/services: topic-parent consistency,
   chapter time bounds, media correlation, publication completeness.
7. Generate TypeScript directly from the migrated SQLite DB using
   `pocketbase-typegen --db`.
8. Never edit generated collection definitions. Domain view models derive from
   generated records; Action input schemas validate raw boundary data
   separately.
9. Use a server-only PocketBase client per request/session context.
   Repositories own data access; UI never imports the SDK client directly.
10. Test migrations on clean, rerun, existing, and disposable down/up
    databases.

## Alternatives Considered

| Option                         | Benefit                                  | Cost                                                  | Verdict                     |
| ------------------------------ | ---------------------------------------- | ----------------------------------------------------- | --------------------------- |
| Dashboard-created schema       | Fast manual setup                        | Not reviewable/repeatable; silent drift               | Rejected                    |
| Hand-written TypeScript schema | Convenient                               | Duplicates DB truth; drifts                           | Rejected                    |
| SQL-only migrations            | Explicit SQL                             | Harder to align with PocketBase collection APIs/rules | Rejected for primary schema |
| JS migrations + DB typegen     | Reviewable, repeatable, typed from truth | Requires 0.40.6 compatibility proof                   | Selected                    |

## Consequences

- Every schema change requires migration, typegen rerun, and tests in the same
  change.
- Production migration is an explicit deployment step.
- Some cross-row invariants cannot be SQL CHECK constraints and need service
  validation plus tests.
- Referenced content should normally be unpublished rather than hard-deleted.
- Canonical content seeds are real product content, not demonstration data;
  later edits belong in studio/new migrations.

## Verification

- PocketBase executable reports 0.40.6 and published archive checksum matches.
- Clean migrate, rerun, upgrade, and down/up tests pass.
- Rule matrix passes for anonymous, two learners, staff, and superuser.
- Typegen reads the real migrated DB and regenerates without diff.
- CRUD and relationships persist across process restart.
- No platform binary, `pb_data`, or privileged credential is committed.
