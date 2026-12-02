# PocketBase Domain Model and Access Contract

Runtime target: PocketBase 0.40.6. Schema source: ordered JavaScript migrations in `pb_migrations/`. Generated TypeScript source: output of `pocketbase-typegen` against the real migrated SQLite database. This document defines business meaning and access; exact migration API syntax is verified against the installed 0.40.6 binary before use.

## 1. Collection Inventory

| Collection | Type | Purpose | Key relations |
|---|---|---|---|
| `users` | Auth | Learner identity | Own preferences, activity, bookmarks |
| `staff` | Auth | Editor identity | Optional lesson/release authorship |
| `platforms` | Base | Mostaql, Nafezly, Upwork, Hareef | Lessons, preferences |
| `interest_topics` | Base | Broad interests | Lesson topics, lessons, preferences |
| `lesson_topics` | Base | Specific lesson subjects | Interest parent, lessons, preferences |
| `experience_levels` | Base | Beginner/developing/professional levels | Lessons, preferences |
| `lessons` | Base | Canonical published/draft lessons | Platform, interest, topics, level, chapters |
| `lesson_chapters` | Base | Ordered text/media chapter content | Parent lesson |
| `learner_preferences` | Base | One preference row per learner | User, platforms, interests, topics, level |
| `lesson_activity` | Base | One progress row per learner/lesson | User, lesson |
| `lesson_bookmarks` | Base | One bookmark row per learner/lesson | User, lesson |
| `app_releases` | Base | Versioned desktop release | Artifacts |
| `release_artifacts` | Base | Executable/ZIP download metadata | Parent release |
| `contact_messages` | Base | Support/contact/recovery messages | None |

No collection is named after a page. No generic `roles` field is user-editable; learner/staff separation is physical.

PocketBase 0.40.6 treats required numeric `0` and required boolean `false` as blank values. Fields whose domain explicitly allows zero or false (`sort`, `startSec`, `positionSec`, `active`, `windowsSupported`) are therefore optional at the collection-validation layer and required by the Astro boundary schemas or publication hooks. This preserves valid domain values without forcing sentinel values such as `-1` or `true`.

## 2. Identity Collections

### `users`

Built-in auth fields plus:

| Field | Type | Required | Rule |
|---|---|---|---|
| `displayName` | Text | Yes | Trimmed, 2–80 chars |
| `created` / `updated` | System dates | Automatic | Never client-edited |

Access:

- Auth collection list/view: own record only.
- Create: public sign-up through validated server action; direct public create may be disabled if Actions use privileged server creation.
- Update: own allowed profile fields; identity/email changes follow verified PocketBase capabilities and product rules.
- Delete: no public direct delete; account deletion runs server-side after password reauthentication and ownership checks.
- No learner can set a role or become staff.

### `staff`

Built-in auth fields plus:

| Field | Type | Required | Rule |
|---|---|---|---|
| `displayName` | Text | Yes | 2–80 chars |
| `created` / `updated` | System dates | Automatic | Superuser-managed |

Access:

- No public self-registration.
- Superuser provisions/deletes staff.
- Staff may authenticate and access only their permitted content/release collections.
- Staff identity is not a learner account and receives no learner-progress permissions.

## 3. Taxonomy Collections

### `platforms`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `code` | Select/text | Yes | Closed set: `mostaql`, `nafezly`, `upwork`, `hareef`; unique |
| `nameAr` | Text | Yes | 2–40 chars |
| `slug` | Text | Yes | ASCII `[a-z0-9-]{3,60}`; unique |
| `descriptionAr` | Text | No | Bounded short copy |
| `sort` | Number | Yes | Integer ≥0 |
| `active` | Bool | Yes | Default true |

Canonical seed values: Mostaql, Nafezly, Upwork, Hareef. Academy platform support does not imply desktop scraper support.

### `interest_topics`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `nameAr` | Text | Yes | 2–60 chars |
| `slug` | Text | Yes | Unique ASCII slug |
| `descriptionAr` | Text | No | Bounded |
| `sort` | Number | Yes | Integer ≥0 |
| `active` | Bool | Yes | Default true |

### `lesson_topics`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `interest` | Relation → `interest_topics` | Yes | Single parent; cascade behavior documented |
| `nameAr` | Text | Yes | 2–60 chars |
| `slug` | Text | Yes | Unique ASCII slug |
| `sort` | Number | Yes | Integer ≥0 |
| `active` | Bool | Yes | Default true |

### `experience_levels`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `code` | Select/text | Yes | `beginner`, `developing`, `professional`; unique |
| `nameAr` | Text | Yes | 2–40 chars |
| `sort` | Number | Yes | Integer ≥0 |
| `active` | Bool | Yes | Default true |

## 4. Learning Content Collections

### `lessons`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `title` | Text | Yes | Keyword-first Arabic core, 10–80 chars |
| `seoTitle` | Text | Yes | Keyword-first, 30–60 chars; unique within published set |
| `headline` | Text | No | Optional longer display headline; not the h1 core |
| `slug` | Text | Yes | `[a-z0-9-]{3,100}`; unique; permanent canonical identifier |
| `summary` | Text | Yes | 40–240 chars |
| `metaDescription` | Text | Yes | Keyword-first, ≤160 chars |
| `content` | Text | Yes | Authored Markdown; parsed and sanitized at render boundary |
| `durationSec` | Number | Yes | Integer 30–7200 |
| `status` | Select | Yes | `draft` or `published`; default draft |
| `platform` | Relation → `platforms` | Yes | Single, active for publication |
| `interest` | Relation → `interest_topics` | Yes | Single, active for publication |
| `topics` | Relation → `lesson_topics` | Yes | One or more; each belongs to selected interest |
| `level` | Relation → `experience_levels` | Yes | Single, active for publication |
| `poster` | File | No | Single safe image; max size/type validated |
| `mediaKind` | Select | Yes | `none`, `upload`, `external`; default none |
| `mediaFile` | File | No | Single safe video when `mediaKind=upload` |
| `mediaUrl` | URL | No | HTTPS external media when `mediaKind=external` |
| `transcript` | Text | No | Bounded authored transcript/captions text |
| `publishedAt` | Date | No | Required when published |
| `sort` | Number | Yes | Integer ≥0 |
| `author` | Relation → `staff` | No | Set by server, not public input |

Correlated rules:

- `mediaKind=none` requires empty `mediaFile` and `mediaUrl`.
- `mediaKind=upload` requires `mediaFile` and empty `mediaUrl`.
- `mediaKind=external` requires HTTPS `mediaUrl` and empty `mediaFile`.
- Published requires all SEO fields, active relations, and `publishedAt`.
- Topic-parent consistency is enforced by action validation and tests; cross-row CHECK cannot express it.
- Deletion is restricted while learner activity/bookmarks exist or uses a documented cascade policy. Preferred: staff cannot hard-delete referenced lessons; unpublish instead.

### `lesson_chapters`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `lesson` | Relation → `lessons` | Yes | Parent; cascade delete only when lesson deletion is allowed |
| `title` | Text | Yes | 2–120 chars |
| `body` | Text | Yes | Authored Markdown; sanitized at render boundary |
| `startSec` | Number | Yes | Integer ≥0 and ≤ parent duration |
| `sort` | Number | Yes | Integer ≥0; unique ordering within lesson where supported |

Public chapter reads require parent lesson `status=published`. Staff can manage all chapters. Start-time consistency is checked in the service because it crosses rows.

## 5. Learner Data Collections

### `learner_preferences`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `user` | Relation → `users` | Yes | Single; unique |
| `platforms` | Relation → `platforms` | Yes for completed onboarding | Multiple active records |
| `interests` | Relation → `interest_topics` | Yes for completed onboarding | Multiple active records |
| `topics` | Relation → `lesson_topics` | No | Multiple; must belong to selected interests |
| `level` | Relation → `experience_levels` | No | Single active record |
| `onboardingCompletedAt` | Date | No | Set only after validated completion |

Ownership rule: `user = @request.auth.id`. Unique user constraint makes this a true one-row-per-learner preference aggregate.

### `lesson_activity`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `user` | Relation → `users` | Yes | Authenticated owner |
| `lesson` | Relation → `lessons` | Yes | Published lesson for learner writes |
| `status` | Select | Yes | `not_started`, `in_progress`, `completed` |
| `positionSec` | Number | Yes | Integer ≥0 and ≤ lesson duration |
| `lastViewedAt` | Date | Yes | Server-set |
| `completedAt` | Date | No | Required when completed; cleared when reopened |

Unique composite: `(user, lesson)`. Ownership rule on every operation. Completion and position are validated against current lesson duration. No staff/cross-user access.

### `lesson_bookmarks`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `user` | Relation → `users` | Yes | Authenticated owner |
| `lesson` | Relation → `lessons` | Yes | Published lesson |
| `created` | Date | Automatic | Server-set |

Unique composite: `(user, lesson)`. Ownership rule on every operation. Bookmark presence is derived from real rows, never a user-editable lesson flag.

## 6. Release Collections

### `app_releases`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `version` | Text | Yes | Semantic version; unique |
| `slug` | Text | Yes | ASCII slug; unique |
| `status` | Select | Yes | `draft` or `published`; default draft |
| `notesAr` | Text | Yes for publish | Accurate bounded release notes |
| `publishedAt` | Date | No | Required when published |
| `windowsSupported` | Bool | Yes | True only for verified Windows release |
| `sort` | Number | Yes | Integer ≥0 |

Canonical v1.0.3 seed is published only after artifact metadata verification. No Android/v3 record is seeded.

### `release_artifacts`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `release` | Relation → `app_releases` | Yes | Parent |
| `kind` | Select | Yes | `windows-x64-portable-exe` or `windows-x64-portable-zip` |
| `fileName` | Text | Yes | Exact verified filename |
| `url` | URL | Yes | Verified HTTPS GitHub release URL |
| `sizeBytes` | Number | Yes | Positive integer matching release metadata |
| `sha256` | Text | Yes | Exactly 64 lowercase hex characters |
| `sort` | Number | Yes | Integer ≥0 |

Unique composite: `(release, kind)`. Public read requires parent release published. Publish validation requires both expected Windows artifacts and complete verified metadata.

## 7. Contact Collection

### `contact_messages`

| Field | Type | Required | Constraints |
|---|---|---|---|
| `name` | Text | Yes | Trimmed 2–80 chars |
| `email` | Email | Yes | Valid email, max 254 |
| `reason` | Select | Yes | `general`, `support`, `password-recovery`, `feedback`, `content` |
| `subject` | Text | Yes | 3–120 chars |
| `message` | Text | Yes | 20–5000 chars |
| `status` | Select | Yes | `new`, `in_progress`, `resolved`; default new |
| `locale` | Text | Yes | `ar` for current launch |
| `created` / `updated` | Dates | Automatic | Server-managed |

Access:

- Public: create only through validated/rate-limited action; no list/view/update/delete.
- Staff: no access.
- Superuser: full management.

The honeypot is checked before persistence and is not treated as meaningful user content. SMTP failure policy must be explicit: the user sees failure/retry unless persistence and required delivery both meet the documented success condition.

## 8. Access Matrix

Legend: **Public** anonymous, **Owner** authenticated learner row owner, **Staff** editor, **Superuser** backend administrator.

| Collection | Public list/view | Public create/update/delete | Learner | Staff | Superuser |
|---|---|---|---|---|---|
| `users` | No | Signup only; own update policy | Own record only | No | Full |
| `staff` | No | No | No | Auth/own identity only | Full/provision |
| `platforms` | Active only | No | Read | Manage | Full |
| `interest_topics` | Active only | No | Read | Manage | Full |
| `lesson_topics` | Active only | No | Read | Manage | Full |
| `experience_levels` | Active only | No | Read | Manage | Full |
| `lessons` | Published only | No | Read published | Manage | Full |
| `lesson_chapters` | Parent published only | No | Read published parent | Manage | Full |
| `learner_preferences` | No | No | Own only | No | Full |
| `lesson_activity` | No | No | Own only | No | Full |
| `lesson_bookmarks` | No | No | Own only | No | Full |
| `app_releases` | Published only | No | Read published | Manage | Full |
| `release_artifacts` | Parent published only | No | Read published parent | Manage | Full |
| `contact_messages` | No | Validated create only | No | No | Full |

Rules are defense in depth. Repositories also filter by publication/ownership so a permissive mistake is less likely, but UI checks never replace collection rules.

## 9. Migration and Seed Plan

Ordered migrations:

1. Create auth collections `staff` and configure built-in `users`.
2. Create taxonomy collections and canonical platforms/interests/topics/levels.
3. Create lessons/chapters.
4. Create learner preferences/activity/bookmarks with ownership rules and unique indexes.
5. Create releases/artifacts.
6. Create contact messages.
7. Add/verify collection indexes and access rules.
8. Seed six canonical authored lessons and verified v1.0.3 release metadata idempotently.

Exact split may adjust after 0.40.6 API verification, but dependency order and schema meaning remain fixed. Every migration has a working down function for disposable DB tests. Seed logic checks for existing slugs/unique keys before inserting so reruns do not duplicate content.

Production startup runs `pocketbase migrate up` explicitly against the deployed `pb_data`. Dashboard schema editing is disabled operationally or treated as an incident because it can create untracked migrations.

## 10. Type Generation Contract

Command shape, after paths are scaffolded:

```text
bunx pocketbase-typegen --db "<absolute-pb-data>/data.db" --out "src/lib/pocketbase/generated.ts"
```

- Run only after migrations succeed.
- Generated file is never hand-edited.
- Generated `Collections` constants are used by repositories.
- Record/response types are the database source of truth.
- Domain view models derive from generated types and add display/SEO transforms.
- Input types for Actions are separate boundary schemas, not copies of every DB field.
- CI reruns generation on a clean migrated DB and fails on unexpected diff.
- Superuser API credentials are not needed for `--db` generation.

Compatibility with PocketBase 0.40.6 is a release gate. If `pocketbase-typegen` 1.6.0 cannot read the schema, investigate a compatible version/config and document the evidence rather than hand-writing collection definitions.

## 11. Repository Contracts

| Repository | Responsibilities |
|---|---|
| `PlatformRepository` | Active/public reads; staff CRUD |
| `TaxonomyRepository` | Interest/topic/level reads and validated staff CRUD |
| `LessonRepository` | Published filtering, slug lookup, catalog query, staff CRUD, relation validation |
| `ChapterRepository` | Ordered chapters, parent-publication enforcement |
| `LearnerRepository` | Own profile/preferences, onboarding |
| `ProgressRepository` | Upsert own activity; toggle own bookmark; history |
| `ReleaseRepository` | Published download view; staff CRUD; artifact completeness |
| `ContactRepository` | Superuser-only reads; server-mediated create |
| `AuthRepository` | Learner/staff password auth, refresh, password change, logout/delete |

Repositories return domain results/errors. They do not render, set cookies directly, or expose raw PocketBase clients to UI Components. Server-only client initialization and session handling live in dedicated modules.

## 12. Database Verification Gates

- Fresh DB migrates from zero to latest.
- Second migrate run is a no-op with no duplicate seeds.
- Existing seeded DB upgrades without data loss.
- Down/up cycle works on disposable DB.
- Every collection's list/view/create/update/delete matrix is tested with anonymous, learner A, learner B, staff, and superuser actors.
- Draft lesson/chapter/release data is inaccessible publicly.
- Cross-user preference/activity/bookmark access fails.
- Duplicate unique keys fail.
- Invalid media correlation, duration, slug, hash, and required publication fields fail.
- Contact create persists; public/staff reads fail.
- Stop/start preserves DB and uploaded files.
- Generated types match live schema and regenerate cleanly.
