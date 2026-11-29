# MostaqlK Web Page Inventory

Approved: 2026-11-27. This is the complete six-group route contract. Dynamic routes represent every eligible record, not a fixed demo page. “Public” means anonymous read access. “Learner” means a valid `users` auth token. “Staff” means a valid `staff` auth token. “Superuser” remains a backend-only actor.

Global SEO rule: every indexable route uses the shared metadata funnel, Arabic title/description, self canonical, Open Graph/Twitter metadata, one server-rendered h1, server-rendered content, and sitemap inclusion. Private, account, studio, system, and error routes are `noindex,nofollow` unless a specific system route is intentionally indexable. Global navigation contains real links, never hash-only stand-ins.

## A. Main Pages

### A1. `/` — Home

- **Purpose:** Explain the academy and desktop product, then route visitors into learning or download.
- **Audience:** New visitors, returning learners, prospective desktop users.
- **Functionality:** Platform selector/reel, canonical lesson previews, how-it-works steps, guest-progress explanation, download CTA, contact/help links.
- **Content:** Accurate Arabic hero copy; four academy platform names; real lesson cards; product/academy distinction; verified Windows v1.0.3 CTA; no fabricated community metrics.
- **Data:** Published platforms, published lessons, release summary, site configuration.
- **Permissions:** Public read.
- **SEO:** Primary phrase “تعلم العمل الحر”; Organization + WebSite JSON-LD; native hero/illustration image with meaningful Arabic alt; links to all main hubs.
- **Navigation:** Header to lessons/download/about/contact/FAQ; footer to legal and account; lesson cards to watch routes.
- **Acceptance:** Anonymous raw HTML contains metadata, one h1, canonical copy and real lesson links; platform interactions do not require JS for basic content; mobile/desktop layouts have no overflow.

### A2. `/lessons` — Lesson Catalog

- **Purpose:** Discover all published lessons by interest, topic, platform, level, and search.
- **Audience:** Guests and learners.
- **Functionality:** Search, platform/interest/topic/level filters, sorting, pagination or complete bounded list, result counts, clear filters, URL-consistent filter state.
- **Content:** Six canonical lesson summaries, derived total duration, useful empty and error copy.
- **Data:** Published lessons with platform/topic/level relations; taxonomy records.
- **Permissions:** Public read of published records only.
- **SEO:** Primary phrase “دروس العمل الحر”; CollectionPage only if valid for the content; native images with lesson-specific alt; server-rendered links to every eligible detail page.
- **Navigation:** Breadcrumb home → lessons; cards to watch; contextual sign-in prompt for cloud sync.
- **Acceptance:** All six lessons are reachable; filters/sort return correct records; malformed query values fail safely; empty and backend-error branches render; derived duration equals record data.

### A3. `/watch/[slug]` — Lesson Detail and Player

- **Purpose:** Deliver one complete lesson and track guest or cloud progress.
- **Audience:** Guests and learners.
- **Functionality:** Render text/chapters, optional real uploaded video or validated external URL, chapter navigation, mark complete, bookmark, resume position, related lessons, local guest storage, authenticated sync.
- **Content:** Six individually authored lessons, objectives, body/chapters, platform/topic context, duration, media when actually supplied, no simulated video.
- **Data:** Published lesson, published chapters, platform/topic/level, learner activity/bookmark when authenticated, local progress when guest.
- **Permissions:** Public published read; owner-only cloud activity/bookmark writes.
- **SEO:** Unique keyword-first title/description per lesson; canonical slug URL; Article or Lesson JSON-LD only when content supports it; unique h1/body/alt; breadcrumbs and hub links; drafts and invalid slugs noindex/404.
- **Navigation:** Breadcrumb home → lessons → lesson; previous/next or related lesson; sign-in CTA preserves intended sync action.
- **Acceptance:** All six detail routes render unique complete content; completion/bookmark persist across reload/restart as applicable; guest/local failure is explained; no media player appears as playable when no media exists.

### A4. `/download` — Desktop Download

- **Purpose:** Provide the real MostaqlK v1.0.3 Windows x64 release with transparent requirements and integrity data.
- **Audience:** Windows users evaluating or installing the desktop app.
- **Functionality:** Portable executable and ZIP choices, checksum display/copy, installation steps, system requirements, release metadata, FAQ, support link.
- **Content:** Verified release URL, sizes, SHA-256 values, Windows-only scope, Mostaql-only desktop scope, illustrative optimized preview.
- **Data:** Published `app_releases` record seeded from verified release metadata.
- **Permissions:** Public read of published release; staff manage in studio.
- **SEO:** Primary phrase “تحميل مستقل إصدارات”; SoftwareApplication JSON-LD only with accurate operating system/download/version data; native preview alt; FAQ schema only for visible matching Q&A.
- **Navigation:** Header/download CTAs; breadcrumb; link to contact/FAQ; footer legal links.
- **Acceptance:** Links match verified GitHub release; no Android/v3/four-source claim; no unsafe same-origin iframe; checksums match source data; missing release data shows a safe unavailable branch.

### A5. `/about` — About

- **Purpose:** Explain the brand mission, academy purpose, desktop-product boundary, and platform-learning scope.
- **Audience:** First-time visitors, learners, partners, support users.
- **Functionality:** Informational sections, accurate platform overview, links into lessons/download/contact.
- **Content:** Mission, product principles, local/privacy posture only where verified, four learning platforms, no invented company identity/history/metrics.
- **Data:** Site configuration and published platform records.
- **Permissions:** Public read.
- **SEO:** Primary phrase “عن مستقل”; Organization context; one h1; real imagery with alt; internal links to academy and download.
- **Navigation:** Breadcrumb; header/footer; contextual lesson and download links.
- **Acceptance:** Copy is consistent with V1 capabilities; all images render; no fabricated entity/address/testimonial/compliance statements.

### A6. `/contact` — Contact and Support

- **Purpose:** Accept real support, feedback, recovery, and general messages and deliver them to staff.
- **Audience:** Guests, learners, and staff-as-users.
- **Functionality:** Contact-reason selection, validated form, honeypot, rate limit, success/failure/retry states, support-assisted password-recovery guidance.
- **Content:** What support can help with, expected manual process without invented SLA, privacy link, no fake phone/address/social links.
- **Data:** Writes `contact_messages`; SMTP delivery through server-only service.
- **Permissions:** Public create only; superuser list/view/update/delete; no public read.
- **SEO:** Primary phrase “تواصل مع مستقل”; indexable; FAQ/contact structured data only when visible content supports it.
- **Navigation:** Header/footer; recovery links from sign-in; return link after submission.
- **Acceptance:** Valid submission persists and sends through configured SMTP/local catcher; invalid input shows field errors; duplicate/bot/rate-limit behavior is safe; success never exposes privileged data.

### A7. `/onboarding` — Learner Onboarding

- **Purpose:** Capture platform interests and topics so the learner receives a relevant starting path.
- **Audience:** Authenticated new learners.
- **Functionality:** Multi-step selection, progress, validation, save/skip behavior defined by implementation, recommendations from real lessons, resume after reload.
- **Content:** Platform and interest/topic choices; explanation of cloud sync; real recommended lessons.
- **Data:** Learner identity, platforms, interest topics, lesson topics, preferences, published lessons.
- **Permissions:** Learner only; writes only own preference row.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Return to profile/lessons; sign-in redirect preserves safe local destination; skip returns to profile.
- **Acceptance:** Anonymous direct access redirects safely; selections persist; recommendation count never exceeds available lessons; reload resumes safely; empty interests produce a useful default branch.

## B. Secondary Pages — Account and Studio

### B1. `/signin` — Learner Sign In

- **Purpose:** Authenticate a learner with email/password and establish a server session.
- **Audience:** Registered learners.
- **Functionality:** Validated form, show/hide password, safe errors, session expiry handling, safe return path, link to sign-up/recovery/contact.
- **Content:** Sign-in explanation and support-assisted recovery notice.
- **Data:** `users` auth collection; session cookie.
- **Permissions:** Anonymous only; authenticated users may be redirected to profile.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Header/profile; sign-up; forgot-password; contact.
- **Acceptance:** Valid credentials set HttpOnly cookie and redirect locally; invalid credentials fail safely; no token in browser storage; rate limiting applies.

### B2. `/signup` — Learner Sign Up

- **Purpose:** Create a learner account and start authenticated onboarding.
- **Audience:** New learners.
- **Functionality:** Email/password/confirmation validation, terms/privacy acknowledgement, duplicate-account handling, session establishment, onboarding redirect.
- **Content:** Account benefits limited to cloud sync/bookmarks/preferences; no verification claim.
- **Data:** `users`; session; optional initial preferences created only through validated flow.
- **Permissions:** Anonymous only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Sign-in; onboarding; legal links.
- **Acceptance:** Valid account persists; duplicate/invalid input produces safe field errors; user is not asked to verify email; password never appears in logs.

### B3. `/forgot-password` — Password Recovery Guidance

- **Purpose:** Explain the real support-assisted recovery process without pretending automated reset exists.
- **Audience:** Learners who cannot sign in.
- **Functionality:** Recovery guidance and contact CTA; no fake reset-email form.
- **Content:** Manual support process, safe identity guidance, link to contact with recovery reason.
- **Data:** None beyond static configuration.
- **Permissions:** Public.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Sign-in; contact.
- **Acceptance:** Page never claims an email was sent; contact flow carries recovery context without collecting passwords.

### B4. `/profile` — Learner Profile and Preferences

- **Purpose:** Show account identity, saved learning preferences, cloud activity summary, and account shortcuts.
- **Audience:** Authenticated learners.
- **Functionality:** View profile, edit display name and preferences, see counts, navigate to history/security/deletion, resume onboarding.
- **Content:** Account data, platform/topic preferences, real progress/bookmark counts.
- **Data:** `users`, `learner_preferences`, `lesson_activity`, bookmarks.
- **Permissions:** Learner; own records only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Breadcrumb; onboarding; profile/history; profile/security; account/delete; lessons.
- **Acceptance:** Cross-user ID access fails; edits persist; counts match records; loading/error/empty branches work.

### B5. `/profile/history` — Learning History

- **Purpose:** Show the learner's real lesson activity and completion timeline.
- **Audience:** Authenticated learners.
- **Functionality:** List completed/in-progress lessons, filter by status, sort by recent activity, paginate, resume links, empty state.
- **Content:** Real activity records; no static fake history.
- **Data:** Owner-scoped `lesson_activity` joined to published lessons.
- **Permissions:** Learner; own activity only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Breadcrumb; profile; lesson resume links.
- **Acceptance:** History matches activity records after completion; no other learner data appears; empty and error branches have recovery links.

### B6. `/profile/security` — Account Security

- **Purpose:** Change password and review active session/account safety information supported by the product.
- **Audience:** Authenticated learners.
- **Functionality:** Current/new/confirmation password form, validation, safe success/failure, sign-out other sessions if implemented through proven PocketBase APIs, link to deletion.
- **Content:** Password guidance and recovery support; no invented MFA/security claims.
- **Data:** `users` auth record; server session.
- **Permissions:** Learner; current password required for normal password change.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Breadcrumb; profile; account/delete; contact.
- **Acceptance:** Wrong old password fails; valid change persists and old token is rejected; errors do not leak secrets.

### B7. `/account/delete` — Delete Account

- **Purpose:** Permanently delete the learner account and learner-owned cloud data.
- **Audience:** Authenticated learners.
- **Functionality:** Explicit consequence copy, password reauthentication, typed confirmation if adopted, submit/cancel, session clearing, success route/message.
- **Content:** Exact deletion scope and irreversibility; no self-service export claim.
- **Data:** `users`, owned preferences/activity/bookmarks; contact messages handled per documented privacy policy without false deletion claims.
- **Permissions:** Learner; reauthentication required.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Profile/security; sign-in after deletion; contact for questions.
- **Acceptance:** Wrong password fails; successful deletion removes owned rows and invalidates session; cancellation changes nothing; destructive test uses isolated account only.

### B8. `/studio/signin` — Staff Sign In

- **Purpose:** Authenticate editorial staff separately from learners.
- **Audience:** Editors provisioned by superuser.
- **Functionality:** Email/password form, safe errors, rate limit, staff-session establishment.
- **Content:** Staff-only access notice; no public staff self-registration.
- **Data:** `staff` auth collection; staff session cookie.
- **Permissions:** Anonymous form; valid staff only afterward.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio after success; public home; support contact.
- **Acceptance:** Learner token cannot enter studio; no staff provisioning UI exists publicly; invalid credentials fail safely.

### B9. `/studio` — Studio Dashboard

- **Purpose:** Give staff an operational overview of content and releases.
- **Audience:** Editors.
- **Functionality:** Summary counts, recent lessons/releases, quick links, safe error/empty branches.
- **Content:** Real counts from permitted collections; no fake analytics.
- **Data:** Staff identity; lessons, taxonomy, releases.
- **Permissions:** Staff read/manage content and releases; no contact/staff access.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell links to lessons/taxonomy/releases; public preview; sign-out.
- **Acceptance:** Counts match database; learner/anonymous access denied; partial data failure is visible and recoverable.

### B10. `/studio/lessons` — Manage Lessons

- **Purpose:** List, search, filter, and open lessons for editing.
- **Audience:** Editors.
- **Functionality:** Search, status/platform/topic filters, sorting, pagination, create CTA, publish-state labels.
- **Content:** Real lesson records including drafts.
- **Data:** `lessons` with relations.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Breadcrumb; new lesson; edit routes; taxonomy.
- **Acceptance:** Drafts visible here but not publicly; filters return correct records; empty/error/retry branches work.

### B11. `/studio/lessons/new` — Create Lesson

- **Purpose:** Create a complete draft lesson with validated content and relationships.
- **Audience:** Editors.
- **Functionality:** Title/slug/summary/content/platform/topics/level/duration/chapters/media fields, validation, draft save, publish action, cancel.
- **Content:** Arabic authoring form with field guidance and SEO preview.
- **Data:** Writes `lessons`; manages related chapters through validated operations.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell; lessons list; edit route after save.
- **Acceptance:** Invalid slug/content/relations rejected; saved draft persists; unpublished content is inaccessible publicly; no fake save.

### B12. `/studio/lessons/[id]` — Edit Lesson

- **Purpose:** Update, publish/unpublish, preview, and delete a lesson safely.
- **Audience:** Editors.
- **Functionality:** Load record, edit fields/chapters/media, validation, optimistic-free save states, preview, publish controls, explicit delete confirmation.
- **Content:** Existing real lesson data and revision-relevant fields supported by schema.
- **Data:** `lessons`, `lesson_chapters`, taxonomy.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Breadcrumb; list; public watch preview when published.
- **Acceptance:** Changes persist; slug changes follow documented redirect/canonical policy; unpublished draft not public; invalid ID is safe 404; deletion requires explicit confirmation.

### B13. `/studio/taxonomy` — Manage Taxonomy

- **Purpose:** Maintain platforms, interest topics, lesson topics, and experience levels without duplicating concepts.
- **Audience:** Editors.
- **Functionality:** Tabbed/sectioned lists, create/edit/disable behavior supported by schema, usage counts, guarded delete when relations exist.
- **Content:** Four canonical platforms and approved taxonomy terms.
- **Data:** `platforms`, `interest_topics`, `lesson_topics`, `experience_levels`.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell; lessons.
- **Acceptance:** Duplicate names/slugs rejected; referenced records are not silently broken; changes reflect in public filters after publication rules.

### B14. `/studio/releases` — Manage Releases

- **Purpose:** List desktop releases and their publication state.
- **Audience:** Editors.
- **Functionality:** Search/sort, create CTA, published/draft labels, open edit routes.
- **Content:** Real v1.0.3 Windows metadata; no fictional Android/v3 rows.
- **Data:** `app_releases`.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell; new/edit release; public download preview.
- **Acceptance:** Published record powers download page; draft artifacts are not exposed publicly; list matches DB.

### B15. `/studio/releases/new` — Create Release

- **Purpose:** Add a verified release with platform, version, artifact URLs, sizes, checksums, and notes.
- **Audience:** Editors.
- **Functionality:** Validated form, URL/sha256/size checks, draft save, publish action.
- **Content:** Release authoring fields and publishing guidance.
- **Data:** Writes `app_releases`.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell; releases list.
- **Acceptance:** Invalid URLs/hashes/platform claims rejected; draft persists; published fields must be complete and accurate.

### B16. `/studio/releases/[id]` — Edit Release

- **Purpose:** Update or unpublish a desktop release.
- **Audience:** Editors.
- **Functionality:** Load/edit metadata, validation, preview, publish/unpublish, explicit delete confirmation.
- **Content:** Existing real release record.
- **Data:** `app_releases`.
- **Permissions:** Staff only.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Studio shell; release list; public download when published.
- **Acceptance:** Public download reflects published data; unpublishing removes public access; delete cannot leave the download page falsely claiming availability.

## C. Complementary Pages

### C1. `/faq` — Frequently Asked Questions

- **Purpose:** Answer product, learning, account, download, privacy, and support questions.
- **Audience:** Visitors, guests, learners.
- **Functionality:** Searchable/category accordions if useful, deep-linkable questions where implemented, contact/download/lesson CTAs.
- **Content:** Real answers consistent with implemented behavior; no invented SLA or capability.
- **Data:** Curated version-controlled FAQ content, optionally CMS-backed only if actually implemented.
- **Permissions:** Public.
- **SEO:** Primary phrase “أسئلة شائعة”; visible Q&A and matching FAQPage JSON-LD; internal links to relevant hubs.
- **Navigation:** Header/footer/help; contact; download; lessons.
- **Acceptance:** Answers open with keyboard and without JS; schema matches visible questions; no contradictory claims.

“How it works” remains a landing-page section, not a thin standalone route. Contextual help routes to FAQ/contact. Pricing, blog, guides, and newsletter routes are deliberately excluded.

## D. System Pages

### D1. `/401` — Authentication Required

- **Purpose:** Explain that a valid session is required and provide recovery.
- **Audience:** Anonymous users attempting a protected action.
- **Functionality:** Sign-in/contact links, safe return destination.
- **Content:** Arabic explanation without technical token details.
- **Data:** None.
- **Permissions:** Public system page.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Sign-in; home; contact.
- **Acceptance:** Protected flows return correct status or redirect to this outcome; no protected data in HTML.

### D2. `/403` — Forbidden

- **Purpose:** Explain that the current identity lacks permission.
- **Audience:** Learners or staff crossing an authorization boundary.
- **Functionality:** Return to permitted area, sign out/switch account guidance.
- **Content:** Non-sensitive explanation.
- **Data:** Optional session role only, never protected resource data.
- **Permissions:** Public system page.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Profile or studio home according to valid role; public home.
- **Acceptance:** Cross-role API/page attempts fail without leaking record existence or content.

### D3. `/404` — Not Found

- **Purpose:** Recover from unknown, deleted, or unpublished resources.
- **Audience:** Any visitor.
- **Functionality:** Useful public links and optional safe search.
- **Content:** Arabic not-found copy.
- **Data:** None.
- **Permissions:** Public.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Home; lessons; download; contact.
- **Acceptance:** HTTP 404 and designed page; unpublished lesson/draft release does not leak metadata.

### D4. `/500` — Server Error

- **Purpose:** Provide a safe failure outcome and retry path.
- **Audience:** Any visitor.
- **Functionality:** Retry/home/contact links; generic error reference where implemented without secrets.
- **Content:** No stack trace or internal endpoint.
- **Data:** None.
- **Permissions:** Public.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Home; contact.
- **Acceptance:** Forced backend failure returns 500/design; logs contain diagnostic detail, HTML does not.

### D5. `/session-expired` — Session Expired

- **Purpose:** Explain expired authentication and preserve a safe intended destination.
- **Audience:** Previously authenticated learners/staff.
- **Functionality:** Reauthentication link, safe return path, local-data warning where relevant.
- **Content:** Arabic session guidance.
- **Data:** Session status only.
- **Permissions:** Public system page.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Correct sign-in route; contact.
- **Acceptance:** Expired-token request produces clear outcome and no stale private data; no open redirect.

### D6. `/offline` — Offline

- **Purpose:** Explain network loss and provide cached/public recovery options.
- **Audience:** Visitors with unavailable network.
- **Functionality:** Retry and cached public navigation where service worker supports it.
- **Content:** Offline guidance and local-progress caveat.
- **Data:** Service-worker cache state only.
- **Permissions:** Public.
- **SEO:** `noindex,nofollow`.
- **Navigation:** Retry; cached lessons/download info if available.
- **Acceptance:** Network interruption reaches the offline experience; no false sync-success claim.

### D7. `/maintenance` — Maintenance

- **Purpose:** Provide controlled unavailable behavior during planned maintenance.
- **Audience:** Any visitor.
- **Functionality:** Static status copy, retry guidance, optional externally configured status link only if real.
- **Content:** No invented maintenance window or SLA.
- **Data:** Deployment configuration only.
- **Permissions:** Public.
- **SEO:** `noindex,nofollow` plus appropriate response status when enabled.
- **Navigation:** Retry; no dead external links.
- **Acceptance:** Maintenance mode serves safely without touching database or leaking internals.

Loading, skeleton, empty, partial, retry, submitting, submission success/failure, invalid, and stale branches are contextual View Renditions defined in `state-matrix.md`, not standalone thin pages.

## E. Legal / Trust Pages

Legal pages are brand-only. They explain implemented practices without naming a nonexistent legal entity, registration number, address, or certification. Final publication wording must match actual deployment, analytics, cookies, storage, and contact behavior.

### E1. `/privacy` — Privacy

- **Purpose:** Explain what data the site processes, why, where it is stored, and how users can request help/deletion.
- **Audience:** All visitors.
- **Functionality:** Informational sections covering accounts, progress, guest local storage, contact messages, cookies, releases, retention, and account deletion.
- **Content:** Brand-only wording aligned with real PocketBase/SMTP/storage deployment.
- **Data:** Version-controlled policy content.
- **Permissions:** Public.
- **SEO:** Primary phrase “سياسة الخصوصية”; indexable; one h1; no unsupported compliance certification claims.
- **Navigation:** Footer; sign-up acknowledgement; account deletion; contact.
- **Acceptance:** Policy reflects real implementation and configuration; links work; no fabricated entity/address.

### E2. `/terms` — Terms of Use

- **Purpose:** Explain acceptable use of academy content, accounts, downloads, and desktop software.
- **Audience:** All visitors.
- **Functionality:** Informational sections and support contact.
- **Content:** Brand-only terms; accurate content/license boundaries; no fabricated jurisdiction/company claims.
- **Data:** Version-controlled policy content.
- **Permissions:** Public.
- **SEO:** Primary phrase “شروط الاستخدام”; indexable; one h1.
- **Navigation:** Footer; sign-up acknowledgement; contact.
- **Acceptance:** Terms match product behavior and do not contradict privacy/download content.

### E3. `/cookies` — Cookie and Local Storage

- **Purpose:** Explain essential session cookies, local guest progress, preferences, and any nonessential storage actually used.
- **Audience:** All visitors.
- **Functionality:** Clear categories and controls if nonessential cookies exist; essential-only operation remains possible.
- **Content:** Actual cookie names/purposes at a safe descriptive level, retention, and management guidance.
- **Data:** Real client storage/configuration inventory.
- **Permissions:** Public.
- **SEO:** Primary phrase “ملفات تعريف الارتباط”; indexable; one h1.
- **Navigation:** Footer; privacy; preference controls where applicable.
- **Acceptance:** No consent banner for nonexistent tracking; documented storage matches browser behavior.

## F. Additional Product Pages

No additional standalone pages are approved. Account/security/history/deletion and editor-management surfaces already live in Group B. “How it works” lives inside `/`. Contextual help lives in `/faq` and `/contact`. No cloud dashboard, pricing, blog, newsletter, or guide routes are introduced.

## Supporting Endpoints and Files

| Route | Purpose | Access | Acceptance |
|---|---|---|---|
| `/api/health` | Report web readiness and PocketBase connectivity without secrets | Public minimal status; detailed diagnostics server-only | Returns bounded JSON/status; no credentials/version internals leaked |
| `/sitemap.xml` | Enumerate canonical indexable routes and published lessons/releases where appropriate | Public | No account/studio/system/API/draft URLs; valid absolute canonical URLs |
| `/robots.txt` | Allow public crawling and reference sitemap | Public | No accidental admin/API/private disallow gaps; does not claim noindex for public pages |
| `/manifest.webmanifest` | Provide install metadata if PWA/offline behavior ships | Public | Icons, Arabic name, theme/background colors valid |
| `/opengraph-image` or equivalent | Generate branded social image if implemented | Public | 1200×630-class output, no secret/personalized data |

## Cross-Page Acceptance Matrix

| Journey | Pages involved | Required outcome |
|---|---|---|
| Anonymous learning | `/` → `/lessons` → `/watch/[slug]` | Content available; local progress/bookmark works; sign-in offered only for cloud sync |
| Registration | `/signup` → `/onboarding` → `/profile` | Real account and preferences persist; session cookie set |
| Returning learner | `/signin` → `/profile` → `/profile/history` | Real identity/activity shown; safe return path |
| Password help | `/signin` → `/forgot-password` → `/contact` | Manual recovery path; no fake reset email |
| Account security | `/profile/security` → `/account/delete` | Current password required; destructive result verified |
| Download | `/` or `/download` → verified GitHub artifact | Accurate version/platform/checksum; no unsupported claim |
| Contact | `/contact` → success | Persisted message and SMTP delivery evidence |
| Lesson publishing | `/studio/lessons/new` → edit → public watch | Draft hidden until publish; then public raw HTML/SEO available |
| Release publishing | `/studio/releases/new` → edit → `/download` | Verified metadata drives real download links |
| Authorization attack | Direct learner/staff/private URLs and APIs | 401/403/404-safe outcomes with no data leakage |
