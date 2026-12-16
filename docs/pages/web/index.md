# Web & Academy Routes (`apps/web`)

> Complete Astro SSR route inventory (`1.0.0`, `canary`). Public content routes render indexable SSR HTML; account, onboarding, studio, and system pages emit `noindex`.
> Stack & deployment: [`../../steering/tech/web/index.md`](../../steering/tech/web/index.md) · Design ref: [`../../../design/surfaces/web/index.md`](../../../design/surfaces/web/index.md).

## Public & Discovery Routes (`index`)

| Route | Source File | Access | Purpose |
|---|---|---|---|
| `/` | `src/pages/index.astro` | Public | Landing hero, platform selector, learning journey, lesson previews, desktop download bridge |
| `/lessons` | `src/pages/lessons.astro` | Public (`?filter` = `noindex`) | Academy catalog search, filter, sort, and pagination |
| `/watch/[slug]` | `src/pages/watch/[slug].astro` | Public (published slugs) | Sanitized Markdown chapters, media, related lessons, learner progress/bookmarks |
| `/download` | `src/pages/download.astro` | Public (when verified release exists) | Real Windows desktop `EXE`/`ZIP` release artifacts + SHA-256 checksums |
| `/about` | `src/pages/about.astro` | Public | Brand story, platform boundary, content principles |
| `/faq` | `src/pages/faq.astro` | Public | 15 Q&As with `FAQPage` JSON-LD and no-JS disclosures |
| `/contact` | `src/pages/contact.astro` | Public | CSRF/honeypot/rate-limited support & password-recovery inquiry form |
| `/privacy`, `/terms`, `/cookies` | `src/pages/{privacy,terms,cookies}.astro` | Public | Legal/trust pages with brand-only disclosures |

## Auth, Learner & Editor Studio Routes (`noindex`)

| Route Group | Source Files | Access | Purpose |
|---|---|---|---|
| **Auth & Recovery** | `signin.astro`, `signup.astro`, `forgot-password.astro` | Public (`noindex`) | Cookie-backed learner sign-in, signup, support-assisted recovery notice |
| **Learner Profile** | `onboarding.astro`, `profile.astro`, `profile/history.astro`, `profile/security.astro`, `account/delete.astro` | Learner only | Platform/topic onboarding, preferences, activity/bookmarks, password update, re-auth delete |
| **Editor Studio** | `studio/signin.astro`, `studio/index.astro`, `studio/taxonomy.astro`, `studio/lessons/{index,new,[id]}.astro`, `studio/releases/{index,new,[id]}.astro` | Staff only | Separate `staff` PocketBase auth for managing lessons, chapters, taxonomy, and releases |

## System & Endpoint Routes

| Route | Source File | Behavior |
|---|---|---|
| `/401`, `/403`, `/404`, `/500` | `src/pages/{401,403,404,500}.astro` | HTTP error status pages without sensitive diagnostics |
| `/session-expired`, `/offline`, `/maintenance` | `src/pages/{session-expired,offline,maintenance}.astro` | State recovery pages (`/maintenance` returns `503` without DB dependency) |
| `/api/health`, `/robots.txt`, `/sitemap.xml` | `src/pages/{api/health.ts,robots.txt.ts,sitemap.xml.ts}` | Health probe, crawl rules, and published lesson sitemap |
