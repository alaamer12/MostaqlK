# Contextual Branch and Data Matrix

This document replaces the unavailable `/states` workflow. It records the binary fact seam required by PVC, the data each View consults, the branches it can present, and the accepted recovery behavior. “Branch” or “case” means a Rendition. “State” appears only when naming the original requirement or a technical persisted status.

## 1. Fact-Source Rules

- A fact source returns data and never renders.
- A View is the only UI unit that reads a fact source and returns markup.
- A View selects exactly one Rendition for its own question.
- A Rendition accepts props only. It does not fetch, subscribe, read cookies, select a sibling Rendition, or choose a case.
- Views may nest. A Rendition may host a nested View but cannot choose between sibling Renditions.
- Pages compose Views and contain no styling or data queries.
- Components deliver purposeful functions; Decorations explain; Aligners position; UI Elements remain feature-blind.
- Async operation ownership stays with the issuing View/service. Shared repositories do not become shared owners.
- Server-rendered branches avoid a client hydration gate that replaces first-packet content.

## 2. Global Fact Sources

| Fact source | Kind | Owner / scope | Returns | Never does |
|---|---|---|---|---|
| `sessionFact` | Server request condition | Request/middleware | Learner, staff, anonymous, expired | Render, expose token |
| `siteConfigFact` | Server configuration | Application | Public URLs/brand/contact configuration | Expose secrets |
| `releaseFact` | Server data | Download View | Published release or unavailable | Invent release |
| `networkFact` | Browser condition | Interactive shell/island | Online/offline/unknown | Claim cloud sync success offline |
| `localProgressFact` | Browser-created data | Watch View island | Guest progress/bookmark/position or storage failure | Access cloud records |
| `actionFeedbackFact` | Browser-created data | Form View island | Idle/submitting/success/failure/field errors | Perform auth by itself |

## 3. Required Branch Vocabulary

| Required condition | Rendition / behavior |
|---|---|
| Initial | Server content or meaningful static shell with reserved geometry |
| Loading | Skeleton/spinner only while actual request is pending; not a client gate around all public content |
| Success | Complete content and next actions |
| Empty | Explain absence and offer a useful action |
| Partial | Render available sections and identify unavailable sections; never pass partial data off as complete |
| Error | Safe Arabic message plus retry/contact path |
| Retry | Preserve safe input and repeat only failed operation |
| Submitting | Disable duplicate submit, announce pending state, keep form values |
| Submission success | Confirm persisted/delivered outcome accurately |
| Submission failure | Field/server errors, preserved input, retry |
| Invalid | Associated field errors, focus first invalid field |
| Unauthorized | 401/sign-in outcome with safe return path |
| Forbidden | 403 outcome without resource details |
| Not-found | 404 with useful navigation |
| Offline | Offline branch; local-only behavior labeled; no false cloud success |
| Stale | Show cached/previous data with staleness notice and refresh action when applicable |

## 4. Public and Learning Views

| View | Fact sources | Branches | Rendition content | Recovery / acceptance |
|---|---|---|---|---|
| `HomeView` | Published platforms/lessons; config | success, partial, error | Real hero, platform navigation, canonical lesson links, accurate CTAs | Missing optional section is omitted visibly; core failure never renders fabricated lessons |
| `PlatformRailView` | Platforms; active selection | initial, success, empty, error | Accessible platform buttons/tabs and matching copy | Selection is URL/state-safe; all content remains available without JS |
| `LessonCatalogView` | Lessons + filters + pagination | initial, loading, success, empty, partial, error, stale | Cards, counts, filters, sort, pagination, clear state | Invalid filters normalize safely; empty offers clear filters; error retries without losing query |
| `LessonCard` | None (props only) | N/A | Decoration/UI composition for one lesson | Never fetches; image dimensions reserved; links are real |
| `LessonWatchView` | Published lesson/chapters; session | initial, success, not-found, unauthorized-for-write, error | Text/chapters, metadata, related lessons, cloud/local action affordances | Draft/missing record is 404-safe; public reading never requires sign-in |
| `LessonMediaView` | Valid media descriptor | unavailable, loading, ready, error | Native text-first content or actual player | No media means an explicit text-first branch, never fake playback |
| `LessonProgressView` | Session + activity/local progress | guest-local, guest-storage-error, cloud-loading, cloud-success, cloud-error, offline, stale | Complete/resume/bookmark controls and sync explanation | Local failure does not block reading; cloud write failure never reports saved |
| `RelatedLessonsView` | Published related records | success, empty, error | Real related links | Empty is omitted or explained; no hardcoded fake recommendations |
| `DownloadView` | Published release | success, unavailable, error | Verified artifacts, hashes, requirements, preview | Missing/invalid release never falls back to mockup v3/Android data |
| `AboutView` | Static editorial content/config | success | Accurate mission/product/platform sections | No data-dependent fake metrics |
| `ContactFormView` | Config + submission feedback | initial, invalid, submitting, success, failure, retry, rate-limited | Labeled fields, reason, privacy notice, status | Honeypot bots receive safe response; user input preserved; success only after persistence/SMTP outcome policy |
| `FaqView` | Curated FAQs + optional filter | initial, success, empty | Accessible question/answer groups | Works without JS; no schema/content mismatch |

## 5. Account Views

| View | Fact sources | Branches | Rendition content | Recovery / acceptance |
|---|---|---|---|---|
| `SignInView` | Auth action + safe return | initial, invalid, submitting, success, failure, unauthorized, rate-limited | Email/password form and recovery links | Safe errors; no token in client storage; safe local redirect |
| `SignUpView` | Auth action | initial, invalid, submitting, success, failure, duplicate-email | Account form and terms/privacy acknowledgement | No verification claim; values preserved on failure |
| `RecoveryGuidanceView` | Static content | success | Manual recovery explanation and contact CTA | Never simulates email sending |
| `OnboardingView` | Session + taxonomy + preference save | loading, initial, invalid, submitting, success, partial, error, unauthorized | Platform/interest/topic steps and real recommendations | Anonymous redirect; save persists; recommendations bounded by real catalog |
| `ProfileView` | Session + own profile/preferences/activity counts | loading, success, partial, error, unauthorized, empty | Identity, preferences, counts, account links | Cross-user access impossible; stale counts refreshed |
| `PreferenceFormView` | Own preferences + taxonomy | initial, invalid, submitting, success, failure | Platform/topic/level controls | Only own row; cancel does not persist |
| `LearningHistoryView` | Own activity + filter | loading, success, empty, partial, error, unauthorized | Real timeline/list and resume links | No static history; preserve filter on retry |
| `PasswordChangeView` | Session + password action | initial, invalid, submitting, success, failure, unauthorized | Current/new/confirmation fields | Old password required; old token invalidated as designed |
| `AccountDeletionView` | Session + reauth/delete action | initial, invalid, submitting, success, failure, unauthorized | Consequences, confirmation, password field | Wrong password changes nothing; success clears session and owned data |
| `SessionExpiredView` | Session condition | expired | Reauthentication and safe return | No stale private content |

## 6. Studio Views

| View | Fact sources | Branches | Rendition content | Recovery / acceptance |
|---|---|---|---|---|
| `StudioGuard` | Staff session | authorized, unauthorized, forbidden, expired | Studio shell or access outcome | Learner token never accepted; no hidden-button-only security |
| `StudioDashboardView` | Permitted counts/recent records | loading, success, partial, error, empty | Real operational summary | No fake analytics; unavailable section is identified |
| `StudioLessonListView` | Staff lesson query/filter | loading, success, empty, partial, error | Draft/published records and actions | Drafts visible only here |
| `LessonEditorView` | Lesson/taxonomy + save feedback | loading, initial, invalid, submitting, success, failure, not-found, forbidden | Full lesson/chapter/media form and preview | Unpublished content stays private; save feedback reflects real DB result |
| `TaxonomyManagerView` | Taxonomy + usage + mutations | loading, success, empty, invalid, submitting, failure, conflict | Manage four taxonomy families | Referenced delete is blocked/explained; duplicate names/slugs rejected |
| `ReleaseListView` | Staff release query | loading, success, empty, error | Real release metadata/status | No fictional releases |
| `ReleaseEditorView` | Release + validation/save | loading, initial, invalid, submitting, success, failure, not-found | Artifact/version/hash/platform form | Publish requires complete verified metadata; unpublish removes public access |
| `ConfirmDeleteView` | Delete action | initial, submitting, success, failure | Consequences and explicit confirmation | No delete without confirmation; failure keeps record intact |

## 7. System and Shell Views

| View | Branches | Behavior |
|---|---|---|
| `ErrorView` | 401, 403, 404, 500, expired | Correct HTTP status, safe copy, useful links, no internal details |
| `OfflineView` | offline, online-restored | Retry/cached navigation; no false sync |
| `MaintenanceView` | maintenance | Controlled status without DB dependency or invented timing |
| `SiteHeaderView` | anonymous, learner, staff, expired; mobile/open/closed | Accessible navigation, correct account links, no protected labels leaking data |
| `SiteFooterView` | static success | Public/legal/help links and accurate product scope |
| `ConsentView` | essential-only, nonessential choice, saved, unavailable | Only if nonessential storage exists; no dark patterns or fake consent |
| `Toast/StatusRegion` | idle, success, warning, error | `aria-live` announcements without focus theft |

## 8. Persisted Status Invariants

| Field | Allowed values | Rule |
|---|---|---|
| Lesson publication | `draft`, `published` | Public list/detail reads published only |
| Release publication | `draft`, `published` | Public download reads published only; complete metadata required |
| Activity status | `not_started`, `in_progress`, `completed` | Transitions validated; completion time required when completed |
| Contact status | `new`, `in_progress`, `resolved` | Superuser-only transitions |
| Lesson media kind | `none`, `upload`, `external` | `none` has no URL/file; upload/external require corresponding validated value |
| Platform code | `mostaql`, `nafezly`, `upwork`, `hareef` | Closed set; unique |
| Learner ownership | record `user` relation equals authenticated learner | Collection rule and repository filter both enforce |

## 9. No-JavaScript and Progressive Enhancement Contract

- Public page content, metadata, headings, lesson text, release details, legal copy, and navigation are server-rendered.
- Primary forms submit through native POST/Actions and receive usable server-rendered feedback.
- Accordions, filters, and navigation have accessible HTML behavior before enhancement.
- Guest progress, interactive filtering, password visibility, and media controls may require JavaScript; their absence is stated and does not block reading.
- Hydrated islands own only their local interaction. They do not replace whole server-rendered pages.
- Offline behavior never implies a failed cloud mutation succeeded.

## 10. Branch Verification Gate

For each implemented View, tests must prove:

1. Every applicable branch in this matrix is selectable.
2. Renditions accept data only and perform no fact-source reads.
3. Loading reserves layout and success/error/empty replace it correctly.
4. Retry preserves safe user input and query state.
5. Unauthorized/forbidden/not-found paths do not leak data.
6. Offline/stale/local-storage failure is distinguishable from cloud success.
7. Accessible status, focus, labels, and keyboard behavior work.
8. No public content is hidden behind a hydration-ready gate.
