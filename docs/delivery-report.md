# MostaqlK Web Delivery Report

Delivery date: 2026-11-29
Status: **implementation and local verification complete; production deployment not executed**
Language: Arabic-first UI; English delivery documentation

## 1. Worktree and repository state

| Item | Value |
|---|---|
| Original worktree | `D:/.Private/MostaqlK` — preserved |
| Unrelated Canary worktree | `D:/.Private/MostaqlK-Canary-Blazor` — preserved |
| Implementation worktree | `D:/.Private/MostaqlK-Web-Astro` |
| Branch | `feat/astro-mostaql-web` |
| Baseline commit | `bf881b4af9977f8c05d2a1c129847494fc5696fe` |
| Base branch verified | `main`, not Canary |
| Commit/push | None; changes remain uncommitted and unpushed |
| Desktop build metadata | `1.0.4.dev3`, build `8`, Windows package `1.0.4.3` |

The existing MAUI application was inspected for domain knowledge, brand assets, and conventions. Its Blazor/MAUI implementation was not reused as the web architecture.

## 2. Confirmed product boundary

- Standalone Arabic-first academy plus Windows desktop-app download bridge.
- Public lesson browsing and reading; accounts are optional for guests.
- Accounts provide cloud-synced preferences, progress, and bookmarks.
- Email/password authentication only; no email verification and no automated password reset.
- Support-assisted password recovery through the real contact form.
- Text-first launch with schema support for later uploaded or external video.
- Four academy platforms: Mostaql, Nafezly, Upwork, Hareef.
- Desktop release: real MostaqlK `v1.0.3` Windows x64 portable EXE/ZIP only.
- No Android release, v3 advertising, cloud project dashboard, or project sync.
- Custom editor studio for lessons, taxonomy, chapters, releases, and download artifacts.
- Contact messages and staff provisioning remain superuser-only.
- Brand-only legal wording; no fabricated legal entity, address, or compliance certification.

## 3. Full page inventory

Detailed per-page purpose, audience, functionality, content, data dependencies, permissions, SEO, navigation, and acceptance criteria are in `docs/requirements/page-inventory.md`.

### A. Main pages

| Route | Implementation | Access / indexing |
|---|---|---|
| `/` | Real platform/lesson/release facts, hero, platform selector, journey, lesson previews, app bridge | Public, index |
| `/lessons` | Real search/filter/sort/pagination, active filters, empty/error/partial branches | Public, index; filtered/no-result variants noindex |
| `/watch/[slug]` | Published-only lesson, sanitized Markdown, chapters, text/media branches, related lessons, progress/bookmarks | Public, index for six published slugs |
| `/download` | Verified release and artifacts, sizes, SHA-256, install/checksum guidance, FAQ | Public, index only when a verified release is available |
| `/about` | Brand story, product boundary, platform scope, content principles | Public, index |
| `/contact` | Validated contact form, CSRF, honeypot, rate limit, persistence, SMTP, recovery guidance | Public, index |
| `/onboarding` | Authenticated platform/interest/topic/level selection and real preference persistence | Learner only, noindex |

### B. Secondary/account/studio entry pages

| Route | Implementation | Access / indexing |
|---|---|---|
| `/signin` | Learner password auth, safe return path, field errors, HttpOnly session | Public, noindex |
| `/signup` | Learner registration and automatic sign-in | Public, noindex |
| `/forgot-password` | Support-assisted recovery guidance; no fake automated reset | Public, noindex |
| `/profile` | Real identity, preferences, progress/bookmark stats, profile update | Learner only, noindex |
| `/profile/history` | Real activity and bookmark history with empty/error branches | Learner only, noindex |
| `/profile/security` | Current-password reauthentication and password change | Learner only, noindex |
| `/account/delete` | Explicit confirmation, email/password reauthentication, privileged deletion | Learner only, noindex |
| `/studio/signin` | Separate staff authentication | Public, noindex |

### C. Studio management pages

| Route | Implementation | Access / indexing |
|---|---|---|
| `/studio` | Staff dashboard and real content counts | Staff only, noindex |
| `/studio/lessons` | Draft/published lesson management, search/status filters | Staff only, noindex |
| `/studio/lessons/new` | Lesson creation with taxonomy, SEO, media, and publication fields | Staff only, noindex |
| `/studio/lessons/[id]` | Lesson editing, chapter CRUD, publish/unpublish/delete | Staff only, noindex |
| `/studio/taxonomy` | Platform, interest, lesson-topic, and experience-level CRUD | Staff only, noindex |
| `/studio/releases` | Release management | Staff only, noindex |
| `/studio/releases/new` | Draft release creation | Staff only, noindex |
| `/studio/releases/[id]` | Release editing and verified artifact CRUD | Staff only, noindex |

### D. Complementary pages

| Route | Implementation | Access / indexing |
|---|---|---|
| `/faq` | Fifteen original Q&As, native no-JS disclosures, matching FAQPage schema | Public, index |

### E. System pages

| Route | HTTP status | Implementation |
|---|---:|---|
| `/401` | 401 | Authentication required, safe recovery actions, noindex |
| `/403` | 403 | Forbidden access, no protected details, noindex |
| `/404` | 404 | Custom not-found page, useful public links, noindex |
| `/500` | 500 | Safe server-error page; sensitive error props are not rendered |
| `/session-expired` | 200 | Expired-session guidance with validated local return path |
| `/offline` | 200 | Offline guidance and progressive online/offline status |
| `/maintenance` | 503 | Static maintenance message independent of database availability |

### F. Legal/trust pages

| Route | Implementation | Access / indexing |
|---|---|---|
| `/privacy` | Actual account, local progress, session, contact, SMTP, retention, deletion, and support behavior | Public, index |
| `/terms` | Brand-only acceptable use, account, content, download, and limitation terms | Public, index |
| `/cookies` | Essential session cookie and local guest-progress storage; no advertising cookies | Public, index |

### G. Additional product pages

None approved or added.

### Supporting endpoints and files

| Route/file | Implementation |
|---|---|
| `/api/health` | Astro plus PocketBase health, no session creation |
| `/sitemap.xml` | 15 canonical indexable entries, generated from real published lesson records |
| `/robots.txt` | Public crawl policy, private/system disallows, sitemap reference |
| `/manifest.webmanifest` | Arabic RTL PWA metadata and 192/512 icons |
| `/opengraph-image.png` | 1200×630 branded social card |
| `/favicon.png`, `/apple-touch-icon.png` | Derived from the approved logo mark |

## 4. Recovered and generated assets

Seven unique JPEGs were recovered from 22 Base64 occurrences across nine mockups. Actual MIME, dimensions, byte length, and SHA-256 were verified without trusting declared MIME. No embedded SVG or font assets were found.

| Final family | Source dimensions | Source bytes | Largest WebP bytes | Usage |
|---|---:|---:|---:|---|
| `collaborative-lesson-planning` | 1200×896 | 704,519 | 70,598 | About/contact/onboarding editorial |
| `freelance-workspace-wide` | 1376×768 | 846,324 | 126,654 | About/download editorial |
| `sketching-mobile-app-wireframes` | 1200×896 | 703,380 | 87,222 | About/interface-planning editorial |
| `freelancer-portrait-in-workspace` | 768×1376 | 671,876 | 65,474 | Home portrait composition |
| `lesson-presenter-at-laptop` | 840×469 | 44,697 | 28,700 | Lesson cards/watch posters |
| `freelance-workspace-overhead` | 840×469 | 70,821 | 58,622 | Alternate lesson cards/watch posters |
| `design-tools-illustration` | 1024×1024 | 602,404 | 24,362 | FAQ/profile illustration |

- Delivery: 17 responsive WebP files, quality 82, effort 4, no crop, no upscale, metadata stripped.
- Deduplicated source: 3,644,021 bytes.
- All delivery variants: 740,752 bytes, **79.67% smaller**.
- Largest-only delivery set: 461,632 bytes, **87.33% smaller**.
- Repeatable recovery: `scripts/recover-assets.mjs`; pruning preserves the separately owned `public/images/brand` directory.
- Full provenance, hashes, dimensions, optimization facts, and verification: `docs/requirements/asset-manifest.md`.
- Brand logo, circular mark, favicon, Apple touch icon, manifest icons, and 1200×630 OG image were generated from `Resources/Images/logo.png` by `scripts/generate-brand-assets.mjs`.
- Legal pages use `mostaqlk-mark-192.webp` at 4,306 bytes instead of the 237,960-byte 512px PNG, a 98.19% page-image reduction.
- Six self-hosted WOFF2 faces cover Arabic and Latin for El Messiri Variable and Almarai 400/700. The three Arabic faces are preloaded; `font-display: optional` prevents late font-swap layout shifts.
- No font CDN or WOFF1 fallback is shipped.
- The unsafe same-origin v3 download iframe was not reused.
- Application source and delivered images contain no `data:image` payloads or large Base64 strings.

## 5. Application architecture

- Astro 7.4.13 with `@astrojs/node` 11.1.14 in standalone mode.
- Server output with selective client islands; no client-side SPA.
- Public content and text are server-rendered in the first HTML packet.
- Native forms and Astro Actions provide no-JavaScript submission paths.
- All browser enhancements are processed TypeScript entry files; no typed inline script is shipped raw. The global `[hidden]` contract is enforced, and checksum controls reserve geometry before enhancement.
- Signed POST/Redirect/GET action-flash middleware preserves success/error feedback without serialized Action responses.
- PVC structure: Pages compose Views; Views read facts and select Renditions; Renditions are props-only; Components own purposeful interactions; adaptive UI sits above base HTML primitives.
- Pages contain no styling, raw colors, token references, or base-tier imports.
- Server-only PocketBase client, repositories, domain transforms, validation, errors, session, and mail are separated from UI.
- Markdown is parsed with Marked and sanitized with DOMPurify before rendering.
- Runtime configuration uses Astro's typed environment schema with server secret access; no privileged value is available to client code.

Key ADRs:

- `docs/adr/web/0001-rendering-routing-and-ui.md`
- `docs/adr/web/0002-data-schema-migrations-and-types.md`
- `docs/adr/web/0003-authentication-sessions-and-security.md`
- `docs/adr/web/0004-visual-assets-seo-and-type-quality.md`
- `docs/adr/web/0005-testing-deployment-and-operations.md`

## 6. TypeScript 7 verification

| Item | Value |
|---|---|
| Compiler | TypeScript `7.0.2` — no downgrade |
| Configuration | `astro/tsconfigs/strictest` plus unchecked-index, exact-optional, verbatim-module, override, fallthrough, and side-effect-import checks |
| Framework types | `astro sync` |
| Type check | `tsc --noEmit` |
| Production build | `astro build` |
| Browser/source verification | 50 Playwright tests plus 22 unit/source tests |

`@astrojs/check@0.9.12` declares support only for TypeScript 5/6. It was not force-installed. The project therefore uses Astro sync/build, strict TypeScript 7, browser tests, and source-structure tests. This does not provide identical `.astro` diagnostics to `astro check` and remains a disclosed limitation.

## 7. SCSS and visual system

Layer chain:

1. `_values.scss` — raw colors, spacing, radii, type, shadows, motion.
2. `_tokens.scss` — role-named runtime CSS custom properties and platform mappings.
3. `_vocabulary.scss` — focus, visually-hidden, surface, and motion mixins.
4. `system/` — adaptive element and navigation skins.
5. `features/` — marketing, lessons, accounts, studio, contact, legal/system styles.
6. `global.scss` — one token import, reset, base typography, reduced-motion handling.

Measured contrast failures from the mockups were corrected before use. Platform accents remain decorative; text and buttons use accessible ink colors. Web units are registered in `UNITS.md`.

## 8. PocketBase installation

| Item | Value |
|---|---|
| Runtime | PocketBase `0.40.6` |
| Host artifact | `pocketbase_0.40.6_windows_amd64.zip` |
| Archive bytes | 13,009,601 |
| Published SHA-256 | `33a2a1d255cadded77346fc7f5de37dca21ba4bad0d9cae0235a50b3b703d6d9` |
| Installed path | `tools/pocketbase/pocketbase.exe` — ignored, not committed |
| Version command | `pocketbase.exe version 0.40.6` |
| API check | `/api/health` returned healthy |
| Admin check | `/_/` returned HTTP 200 locally |
| Repeatable installer | `scripts/install-pocketbase.mjs` downloads and verifies the official checksum |

## 9. Collections and relationships

| Collection | Purpose and key relations |
|---|---|
| `users` | Learner auth identity; owns preferences, activity, and bookmarks |
| `staff` | Separate editor identity; no public registration or learner permissions |
| `platforms` | Mostaql, Nafezly, Upwork, Hareef |
| `interest_topics` | Broad interest taxonomy |
| `lesson_topics` | Specific topics belonging to one interest |
| `experience_levels` | Beginner, developing, professional |
| `lessons` | Canonical content; platform, interest, topics, level, optional staff author |
| `lesson_chapters` | Ordered text/media chapter content belonging to a lesson |
| `learner_preferences` | One row per learner; selected platforms/interests/topics/level |
| `lesson_activity` | One progress row per learner/lesson |
| `lesson_bookmarks` | One bookmark row per learner/lesson |
| `app_releases` | Versioned desktop release metadata |
| `release_artifacts` | Verified EXE/ZIP URL, size, and SHA-256 per release |
| `contact_messages` | Private support/contact/recovery requests |

Unique constraints cover platform/interest/topic/level codes and slugs, lesson slugs and published SEO titles, release versions/slugs, one preference per learner, one activity/bookmark per learner/lesson, and one artifact per release/kind.

PocketBase 0.40.6 treats required numeric zero and required boolean false as blank. Zero/false-capable fields are optional at the collection-validation layer and required by Astro boundary schemas or hooks; sentinel values are not used.

## 10. Migrations and canonical content

Ordered JavaScript migrations in `pb_migrations/`:

1. `1691000000_identity.js`
2. `1691000001_taxonomy.js`
3. `1691000002_learning.js`
4. `1691000003_learner_data.js`
5. `1691000004_releases.js`
6. `1691000005_contact.js`
7. `1691000006_allow_zero_and_false.js`
8. `1691000007_seed_lessons.js`

Canonical seed content:

- Four platforms, five interests, six lesson topics, three levels.
- Six published Arabic lessons and 24 chapters.
- Exact total duration: 920 seconds.
- Real MostaqlK `v1.0.3` release and both verified Windows artifacts.
- No demonstration users, fake progress, fake contact rows, Android release, or v3 release.

The two missing mockup watch lessons were fully authored: `portfolio-without-clients` and `micro-tasks-income`. All six bodies are unique and contain practical examples, steps, mistakes, and checklists.

Migration verification passed:

- Fresh database from zero.
- Immediate rerun with no duplicate seeds.
- Full down/up rollback and reapply.
- Existing database upgrade path.
- Restart persistence.
- Transactional cleanup of disposable test databases.

## 11. Type generation

```text
bunx pocketbase-typegen \
  --db "<absolute-pb-data>/data.db" \
  --out "src/lib/pocketbase/generated.ts"
```

- Generated from the actual migrated PocketBase 0.40.6 SQLite database.
- `pocketbase-typegen` 1.6.0 completed successfully.
- Repeated generation produced identical SHA-256 `adb09d56e467add5992493d64e85f4bff4b99425aa67d5a0665114f67dcc0c9c`.
- The generator writes to a temporary file and refuses to replace committed types if the database is missing business collections, preventing stale-schema corruption.
- Generated collection constants and record/response types are the database source of truth.
- Generated definitions are never hand-edited or manually duplicated.
- Repeatable wrapper: `bun run db:typegen`.

## 12. Authentication, sessions, and access control

- Separate `users` and `staff` auth collections.
- Password authentication occurs server-side through the PocketBase SDK.
- PocketBase tokens are stored only in an HttpOnly, SameSite=Lax cookie; production enables Secure and the `__Host-` cookie name.
- Session payloads are HMAC-signed with a server-only secret.
- CSRF tokens protect form mutations.
- Origin checks, rate limits, honeypot validation, and safe local return paths are implemented.
- Protected routes are guarded in middleware and independently authorized by PocketBase rules.
- Learner-owned rows enforce `user = @request.auth.id`; staff cannot access learner data.
- Public reads are restricted to active taxonomy, published lessons/chapters/releases/artifacts.
- Contact reads/updates/deletes and staff provisioning are superuser-only.
- Account deletion requires email/password reauthentication and a server-side privileged operation.
- Superuser credentials are runtime server secrets and never appear in client bundles or HTML.
- Single-line boundary fields reject control characters; multiline content remains allowed only where intended.
- Health failures are explicitly `no-store`; 5xx Action failures emit safe server-side diagnostics without user data or secrets.
- Contact SMTP failure after persistence reports that the message was saved and must not be resubmitted blindly.
- `pb_hooks/validation.pb.js` enforces media correlation, topic-parent consistency, publication completeness, chapter/progress bounds, artifact requirements, contact defaults, and referenced-lesson delete protection.

## 13. Real database and security verification

The isolated PocketBase harness passed **242 assertions across 60 groups**:

- Anonymous, learner A, learner B, staff, and superuser actor isolation.
- Active/published visibility and draft hiding.
- Cross-user preference/activity/bookmark denial.
- Duplicate unique-key rejection.
- Invalid media, duration, slug, hash, publication, taxonomy, and release rejection.
- Contact persistence with public/staff read denial.
- Keyword-first lesson metadata, 500+ word bodies, masked-body uniqueness, and low eight-word shingle similarity across all six lessons.
- Restart persistence.
- Migration rerun and down/up lifecycle.
- No credential or token material in the JSON report.

The harness uses random in-memory credentials, ephemeral ports, and disposable `scratch/pb-test-*` data, then removes its database and stops its server.

## 14. Automated verification results

| Command / audit | Result |
|---|---|
| `bun run typecheck` | Pass |
| `bun run test` | **27/27** unit and source-architecture tests |
| `bun run test:db` | **242/242** assertions, 60 groups |
| `bun run build` | Pass; standalone Node output produced |
| `bunx playwright test` | **59/59** tests |
| WCAG A/AA axe scans | **12/12** routes with no serious/critical violations |
| First-packet SEO audit | **15/15** routes at **90/100**, none truncated at 500 ms |
| Mobile performance budgets | Pass: ≤25 KB JS, ≤50 KB CSS, ≤160 KB fonts, CLS ≤0.1 |
| Measured client payload | 21,900 bytes total JS, 38,649 bytes CSS, 145,356 bytes WOFF2 |
| Live mobile CLS audit | Maximum 0.0265; all other measured mobile routes ≤0.0011 |
| SSR benchmark | Warm p50: home 14 ms, lessons 12 ms, watch 24 ms, download 7 ms, privacy 4 ms |
| Asset recovery rerun | Pass; deterministic; source/public scans empty |
| Secret scan of `dist/client` | No superuser/session/SMTP/contact secret matches |
| Unsafe source scan | No iframe, CDN script host, `javascript:` URL, or embedded image Base64 in `src` |
| Internal-link crawl | No internal link returned a server error |
| Live public runtime audit | Zero page errors, console errors, broken images, or failed requests |
| Mobile overflow | Pass on home, lessons, download, contact, FAQ |
| Image decoding | Zero broken images after forcing lazy loads |
| Standalone startup | `scripts/start.mjs` prewarms sanitizer and public PocketBase reads, then serves `dist/server/entry.mjs` |

The SEO score is 90 rather than 100 only because the local audit uses HTTP and Arabic keywords cannot appear in the approved transliterated slugs. Those ten points are expected to change only partially under a real HTTPS deployment; the URL-language criterion remains a deliberate Arabic-content/ASCII-slug tradeoff.

## 15. Production deployment and operations

Full instructions are in `docs/deployment.md`.

Required order:

```sh
bun install --frozen-lockfile
bun run db:install
bun run db:migrate
bun run db:typegen
bun run assets:recover
bun run assets:brand
bun run typecheck
bun run test
bun run test:db
bun run build
bunx playwright test
```

Production topology:

- PocketBase on a private/loopback interface with persistent `pb_data`.
- Astro Node standalone server behind an HTTPS reverse proxy.
- Environment variables supplied by the service manager; the Node adapter does not auto-load runtime `.env` files.
- Secure HttpOnly session cookie and strong random `SESSION_SECRET`.
- Server-only SMTP and privileged account-deletion credentials.
- Private/restricted PocketBase admin; no public superuser exposure.
- Explicit migrations, type generation, health checks, backups, restore tests, and log retention.
- Stop PocketBase before copying/restoring the full `pb_data` directory.

## 16. Remaining limitations and production-only work

1. No production host, domain, TLS certificate, process manager, or CDN was supplied; deployment configuration is documented but not executed.
2. Docker is unavailable locally, so no container runtime claim is made.
3. Live third-party SMTP was not available; delivery was verified with a local SMTP catcher.
4. `@astrojs/check` does not officially support TypeScript 7; the alternative verification stack is documented above.
5. Visual parity was manually inspected through desktop/mobile captures, not pixel-diffed against every original mockup.
6. No real uploaded video file was browser-tested; text-first lessons are the verified launch branch.
7. Production device matrix, CDN behavior, backup restoration on the target host, and secret rotation remain operator tasks.
8. The social card uses the approved Arabic logo mark with a Latin tagline because the local SVG renderer did not shape Arabic text reliably.
9. On a very slow first visit, `font-display: optional` may use the system fallback to avoid layout shift; the cached self-hosted font is used on subsequent loads.

## 17. Skills and unavailable-skill substitutes

Used: `implement`, `planner`, `grill-me`, `pvc`, `styling`, `typing`, `seo`, `assets`, `subagent`, `parallelize`, `document`, `in-app-browser`, repository `frontend-design`, `using-agent-skills`, and `version-bumping`.

Unavailable required skills:

- `/pages` → replaced by the explicit six-group page inventory and route contracts.
- `/architecture` → replaced by planner/implement plus the UI architecture document and ADRs.
- `/states` → replaced by `docs/requirements/state-matrix.md` and explicit branch acceptance tests.

No unavailable skill is claimed as used.

## 18. Delivery conclusion

The standalone MostaqlK academy, Windows download bridge, learner account system, editor studio, legal/system pages, PocketBase schema, generated types, security controls, SEO system, tests, and deployment documentation are implemented in the isolated feature worktree. Local definition-of-done gates pass. The remaining work is production-environment provisioning and operator validation, not missing application implementation.
