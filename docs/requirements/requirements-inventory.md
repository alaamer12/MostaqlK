# MostaqlK Web Requirements Inventory

Status: approved for implementation. Date: 2026-11-27. Language: Arabic-first RTL. Product version: V1.

This inventory is the durable contract behind `.planner/request.md`, the approved hypotheses, `page-inventory.md`, `state-matrix.md`, and `asset-manifest.md`. “Must” means a release gate. Mockup behavior is evidence of intent, not authority to ship simulations or inaccurate claims.

## 1. Source Coverage

| Source | Coverage | Product interpretation |
|---|---|---|
| `landing.html` | Hero, platform reel, lesson preview, how-it-works, trust/community prompts, footer | Implement as real landing sections with server-rendered navigation and canonical lesson links |
| `lessons.html` | Six-card catalog, platform/topic filters, sort, search, counts | Implement real catalog queries, URL-consistent filters, six canonical records, empty/error branches |
| `watch [slug].html` | Four watch layouts, chapters, completion, bookmark, notes-like interactions, related lessons | Implement one responsive detail template for all six authored lessons; media-ready without fake playback |
| `download.html` | Windows download cards, checksums, feature claims, requirements, preview iframe, FAQ | Implement verified v1.0.3 Windows artifacts; remove v3/Android claims and unsafe iframe |
| `about.html` | Mission, product/academy separation, platform context, imagery | Implement accurate brand and product story without invented metrics or legal identity |
| `contact.html` | Contact reasons, form, support/recovery messaging, direct links | Persist messages and deliver through SMTP; no fake send |
| `sign.html` | Sign-in/sign-up, validation, platform/topic preferences | Implement two explicit account routes, real auth, validated preferences, safe error behavior |
| `onboarding.html` | Platform/topic selection, progress formula, recommendations | Authenticated only; use saved selections and real lessons; no contradictory progress formula |
| `profile.html` | Profile, preferences, activity/history, security, deletion | Implement owner-scoped data and real account controls |
| Existing V1 docs | Domain, product boundaries, platform semantics, release/version constraints | Override inaccurate mockup claims |
| Original attachment | Full delivery, security, test, SEO, deployment, reporting requirements | Release authority |

## 2. Product and Content Requirements

| ID | Requirement | Source | Acceptance evidence |
|---|---|---|---|
| PROD-01 | Site is an academy plus desktop-app download bridge | Confirmed interrogation | Landing, navigation, about, and download copy consistently explain both surfaces |
| PROD-02 | No cloud project dashboard or project sync | Confirmed interrogation | Route inventory and navigation contain no such surface |
| PROD-03 | Public users can browse and watch all published lessons | Mockups + confirmation | Anonymous browser reaches catalog and every canonical watch page |
| PROD-04 | Accounts are optional for learning and required only for cloud sync | Confirmed interrogation | Guest progress works locally; cloud actions require auth |
| PROD-05 | Arabic-first launch only | Confirmed interrogation | `<html lang="ar" dir="rtl">`; no incomplete English route fork |
| PROD-06 | Four academy platforms: Mostaql, Nafezly, Upwork, Hareef | Mockups + confirmation | Taxonomy and filters use canonical platform records |
| PROD-07 | Desktop v1.0.3 supports Windows/Mostaql only | V1 docs + release API | Download page makes no Android, v3, or four-source desktop claim |
| PROD-08 | Six canonical lessons, including two without watch mockups | Requirements analysis + confirmation | Six published records and six reachable unique detail pages |
| PROD-09 | Two-level taxonomy: interests and lesson topics | Confirmed interrogation | Separate related collections and independent filter behavior |
| PROD-10 | Initial lessons are text-first; schema supports later uploaded or external video | Confirmed interrogation | Real text/chapter content renders; empty media is not simulated as playing |
| PROD-11 | Duration and lesson counts derive from records | Requirements analysis | Catalog totals match canonical seconds and available lessons |
| PROD-12 | No invented users, testimonials, ratings, legal identity, or compliance claims | Attachment + confirmation | Copy audit contains no unsupported factual claims |
| PROD-13 | FAQ answers real product/support questions | Implied complementary scope | FAQ route exists, is linked, and uses accordions that work without JS |
| PROD-14 | Contact supports password-recovery assistance | Confirmed interrogation | Form reason includes recovery; copy explains manual process and never claims automated reset |

## 3. Route and Navigation Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| ROUTE-01 | Implement every route in `page-inventory.md` | Route crawl has expected status, title, and canonical/noindex behavior |
| ROUTE-02 | Replace hash-only mockup navigation with real links | Header/footer/mobile navigation use `<a href>` and active route semantics |
| ROUTE-03 | Unknown routes return a designed Arabic 404 with useful links | Browser and HTTP test receive 404 plus navigable recovery |
| ROUTE-04 | Authentication/authorization failures map to 401/403/session-expired outcomes | Direct URL tests prove redirects or correct status without data leakage |
| ROUTE-05 | Private routes are not prerendered or indexed | Response contains noindex; sitemap excludes them |
| ROUTE-06 | Studio and learner areas have separate shells and guards | Learner cannot access studio; staff role is backend-enforced |
| ROUTE-07 | Download, sign-in, sign-up, lessons, about, contact, FAQ, privacy, terms, and cookies have persistent navigation paths | Crawl link graph reaches each public route |
| ROUTE-08 | Breadcrumbs exist on detail, account, studio, and legal pages where hierarchy aids orientation | Server-rendered nav and matching structured data where justified |
| ROUTE-09 | Forms preserve safe user input after validation/server failure | Integration/browser tests demonstrate recovery without data loss |

## 4. Data and PocketBase Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| DATA-01 | Install official PocketBase 0.40.x binary for Windows amd64 | Archive checksum matches published SHA-256; executable reports 0.40.6 |
| DATA-02 | Verify API and admin accessibility locally | `/api/health` and admin login page return expected responses; admin stays restricted |
| DATA-03 | Do not commit platform binaries | `.gitignore` excludes `tools/pocketbase/`; Git status contains no binary |
| DATA-04 | Model business entities, not pages | Collection review matches the approved domain model |
| DATA-05 | JavaScript migrations are the schema source of truth | All schema changes exist in ordered `pb_migrations` files |
| DATA-06 | Migrations run on clean and existing databases | Automated tests create fresh DB, migrate twice, and prove idempotent applied state |
| DATA-07 | Down migrations work for disposable test databases | `migrate down` test succeeds; no real user DB is touched |
| DATA-08 | Generate types from the actual migrated SQLite schema | `pocketbase-typegen --db` succeeds; generated collection constants match live schema |
| DATA-09 | Never hand-edit generated collection definitions | Generator rerun produces no diff after migrations are unchanged |
| DATA-10 | Implement real list/detail/create/update/delete operations required by product | Integration tests assert persisted rows and collection rules |
| DATA-11 | Implement relations and safe expansion | Lesson/platform/topic/chapter/user/release relations resolve without leaking drafts |
| DATA-12 | Implement filtering, sorting, and pagination | Catalog and studio tests cover search, filters, sort, page bounds, and invalid values |
| DATA-13 | Prevent duplicate learner progress/bookmarks/preferences | Unique constraints and tests reject duplicates for one learner/entity |
| DATA-14 | Contact messages and staff provisioning are superuser-only | Public/staff API attempts cannot list or mutate them |
| DATA-15 | Persist across restarts | Stop/start PocketBase against same `pb_data`; records and files remain |
| DATA-16 | Validate persisted invariants in DB where practical | Required fields, enum/select bounds, unique keys, and ownership constraints are tested |
| DATA-17 | Use isolated test databases and accounts | Tests use dedicated data dir and deterministic seeds, never production data |
| DATA-18 | Support real uploaded files or external media URLs when provided | Validation rejects unsafe/invalid values; public delivery never exposes storage secrets |

## 5. Identity, Sessions, and Security Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| SEC-01 | Separate learner and staff auth collections | Tests prove tokens from one collection cannot authorize the other area |
| SEC-02 | Server-side PocketBase client initialization | No privileged URL/token/credential appears in client JavaScript |
| SEC-03 | HttpOnly, Secure, SameSite session cookie | Browser inspection shows cookie flags and no auth token in localStorage/sessionStorage |
| SEC-04 | CSRF/origin protection on mutations | Missing/invalid origin is rejected server-side |
| SEC-05 | Least-privilege collection rules | Automated anonymous/learner/staff/superuser matrix covers list/view/create/update/delete |
| SEC-06 | Public read only for published content/chapters/releases | Draft/unpublished records return no public data |
| SEC-07 | Learners access only their own preferences/activity | Cross-user reads/writes fail even when IDs are known |
| SEC-08 | Staff manage lessons/taxonomy/releases only | Staff attempts on contact/staff collections fail |
| SEC-09 | Contact submissions are rate-limited and honeypot-protected | Automated tests exercise limit and silent bot rejection |
| SEC-10 | Validate all untrusted input before use | Zod boundary schemas and negative tests cover malformed, oversized, and wrong-type data |
| SEC-11 | Password change requires current password | Wrong/missing old password fails; successful change invalidates old session as designed |
| SEC-12 | Account deletion requires password reauthentication | Wrong password fails; success removes learner-owned records and clears session |
| SEC-13 | Safe authentication errors | Responses do not reveal whether another account uses an email beyond approved UX behavior |
| SEC-14 | SMTP secrets are server-only | Client bundle scan finds no SMTP/PocketBase privileged values |
| SEC-15 | No XSS from CMS or form content | Escaping tests and CSP/browser checks reject markup/script injection |
| SEC-16 | No open redirects | Return-to validation accepts only local safe paths |
| SEC-17 | Rate-limit auth and sensitive operations | Repeated attempts receive bounded responses without account enumeration |
| SEC-18 | Production admin is not publicly exposed by default | Deployment docs require private network/VPN/superuser IP restrictions |

## 6. UI, Accessibility, and State Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| UI-01 | Mobile-first responsive layouts at verified breakpoints | Browser screenshots and overflow checks at mobile/tablet/desktop |
| UI-02 | High fidelity to warm editorial mockup direction | Visual comparison of key routes at matching viewport widths |
| UI-03 | Semantic landmarks, headings, lists, tables, and forms | Accessibility snapshot has one h1 and logical hierarchy per route |
| UI-04 | Keyboard operability and visible focus | Browser keyboard journey reaches all controls without trap |
| UI-05 | Accessible names and descriptions | Icon buttons, filters, tabs, accordions, and form fields expose names |
| UI-06 | Field-level errors and submission status announcements | Invalid forms associate errors and announce success/failure |
| UI-07 | Reduced-motion support | CSS disables nonessential animation under `prefers-reduced-motion` |
| UI-08 | No layout shift from images/fonts/async content | Width/height or aspect ratio reserved; font strategy avoids uncontrolled swap |
| UI-09 | Every contextual branch in `state-matrix.md` is implemented where applicable | Component/browser tests cover branch selection and recovery |
| UI-10 | No-JS fallback for core content and primary forms | Disabled-JS browser can read public pages and submit standard forms |
| UI-11 | Offline page and stale/retry messaging | Service worker/offline behavior and network-failure branch are tested |
| UI-12 | Clear guest/cloud progress distinction | UI states what is local, what syncs, and what happens on sign-in |
| UI-13 | Empty catalogs/history/studio lists have useful next actions | Empty branch tests verify copy and links |
| UI-14 | No console errors during golden paths | Browser console/network inspection is clean |

## 7. Asset and Styling Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| ASSET-01 | Decode all 22 Base64 occurrences into seven verified unique files | Manifest lists original reference, MIME, dimensions, hash, final files, usage |
| ASSET-02 | Detect actual MIME rather than trusting declared MIME | Magic-byte checks recorded |
| ASSET-03 | Inspect SVG safety before reuse | No script, event handler, external reference, import, or unsafe URL |
| ASSET-04 | Optimize without visible quality loss | Optimized dimensions/bytes recorded and browser render inspected |
| ASSET-05 | Remove large Base64 strings from application source | Repository search finds no embedded raster payload |
| ASSET-06 | Use meaningful filenames and proper directories | Asset manifest and imports agree |
| ASSET-07 | Self-host exact Almarai/El Messiri fonts with valid licensing | Font files load locally; no runtime third-party font dependency |
| ASSET-08 | SCSS uses role tokens and downward-only layers | Import graph and literal scan pass |
| ASSET-09 | No monolithic stylesheet or page-local styling | Module files exist; page style-block scan is empty |
| ASSET-10 | Correct measured contrast failures | Automated contrast tests meet WCAG AA for text and controls |
| ASSET-11 | Static illustrative product preview replaces unsafe iframe | No same-origin unsandboxed iframe; image is labeled illustrative |
| ASSET-12 | Update `UNITS.md` for new reusable web units | Every new global primitive/component has a row in the same change |

## 8. SEO Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| SEO-01 | Unique Arabic title and description per indexable route | Raw first-packet audit per route |
| SEO-02 | Canonical URLs use one consistent origin/slash policy | Metadata builder tests and production config agree |
| SEO-03 | Open Graph/Twitter metadata and social image | Raw HTML contains valid localized metadata and absolute image URL |
| SEO-04 | Justified structured data only | Organization/WebSite on home; BreadcrumbList where relevant; Lesson/Article/FAQPage only when content supports it |
| SEO-05 | Exactly one server-rendered h1 per page | Source and raw-HTML tests |
| SEO-06 | Keyword-bearing headings, prose, native images, and alt text | SEO audit and content review |
| SEO-07 | Sitemap and robots cover public indexable routes only | Parsed sitemap contains canonical published lessons and public pages; no private routes |
| SEO-08 | Private/system/error pages are noindex | Raw response metadata test |
| SEO-09 | Metadata/content are in first HTML packet | No client-only provider gate; audit script measures real bytes |
| SEO-10 | Data-bound templates cannot silently overflow SEO windows | Assumption ledger, upstream bounds, keyword-preserving gates, and extreme fixture tests |
| SEO-11 | No thin duplicate lesson pages | Mask-the-title uniqueness test finds lesson-specific body content |
| SEO-12 | Every public entity is linked from a server-rendered hub | Catalog emits real links to all six lessons |
| SEO-13 | Broken internal links are a release failure | Crawl and E2E link checks pass |
| SEO-14 | SEO scores are reported from real audits, never guessed | `seo_audit.py` output saved for every indexable route |

## 9. Testing and Quality Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| TEST-01 | Strict TypeScript 7 check | `tsc --noEmit` or native TS7 command exits zero |
| TEST-02 | Unit tests for domain transforms, validation, metadata, sessions, progress, and utilities | Test runner reports meaningful assertions |
| TEST-03 | Database tests for migrations, constraints, rules, and persistence | Real PocketBase process and isolated DB |
| TEST-04 | Integration tests for Actions, repositories, auth, uploads, and SMTP boundary | Real local service calls, not mocked fake success presented as integration |
| TEST-05 | Component tests for Renditions and accessible primitives | Branch, keyboard semantics, and labels tested |
| TEST-06 | E2E tests for public, guest, learner, staff, and failure journeys | Browser runner passes with real local Astro/PocketBase |
| TEST-07 | Visual regression for key routes and viewports | Screenshot baselines/diffs reviewed |
| TEST-08 | Accessibility audit | Automated checks plus manual keyboard/screen-reader-oriented review |
| TEST-09 | Security tests for authorization and secret exposure | Rule matrix, bundle scan, CSRF/rate-limit tests |
| TEST-10 | Production build | `astro build` succeeds under pinned runtime/dependencies |
| TEST-11 | Preview/production smoke test | Built server serves pages/API/health with no console errors |
| TEST-12 | No failing tests may be hidden or omitted | Final report lists every run and remaining failure |

## 10. Operations and Delivery Requirements

| ID | Requirement | Acceptance evidence |
|---|---|---|
| OPS-01 | Environment configuration is validated and documented | Required server-only/public variables listed; missing values fail clearly |
| OPS-02 | Do not edit `.env` files directly | Configuration uses documented templates and runtime environment |
| OPS-03 | Persistent PocketBase DB and uploaded-file storage | Deployment config mounts durable volumes; no temp-filesystem default |
| OPS-04 | Repeatable migration and type-generation commands | Clean checkout instructions succeed in order |
| OPS-05 | Health checks for web and PocketBase | `/api/health` and PocketBase health endpoint documented/tested |
| OPS-06 | HTTPS and reverse proxy configuration | Production example terminates TLS and forwards correct headers |
| OPS-07 | Restricted admin exposure | Docs require private access, strong superuser secret, and optional MFA/IP restriction |
| OPS-08 | Backup and restore procedure for `pb_data` | Stopped-service copy and isolated restore test documented |
| OPS-09 | Logging and error handling | Request/app errors are observable without logging secrets or tokens |
| OPS-10 | SMTP configuration | Local catcher test proves delivery path; production variables documented |
| OPS-11 | Version tag/build code increments before rebuild-related changes | Project version files updated once before source scaffold/rebuild |
| OPS-12 | Preserve unrelated worktrees/changes | Final Git/worktree audit confirms original and Canary worktrees untouched |
| OPS-13 | No commit or push without explicit request | Delivery remains working-tree changes only |
| OPS-14 | Final report contains every attachment-required delivery field | `docs/delivery-report.md` checklist complete or limitation explicitly recorded |

## 11. Deliberate Exclusions

- Android application or download.
- MostaqlK v3 claims.
- Desktop scraper support for Nafezly, Upwork, or Hareef.
- Cloud project dashboard or synchronization.
- Automated email verification or password-reset emails.
- Self-service data export.
- Pricing, paid plans, blog, newsletter, or guide library without supplied scope/content.
- Fabricated testimonials, user counts, ratings, legal entities, addresses, or certifications.
- A client-side SPA that hides all content behind hydration.
- Fake database operations, in-memory-only production persistence, or demo records presented as real content.

## 12. Definition of Done

The release is complete only when all applicable Must requirements have passing evidence, all required pages/assets/migrations/types exist, the production build and browser smoke tests pass, security constraints are proven, documentation is reproducible, and every remaining limitation is stated plainly. A green typecheck alone is not completion.
