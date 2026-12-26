# Web Delivery Summary (`apps/web`)

> Recorded delivery benchmark and verified local suite summary for `apps/web`
> (delivery snapshot 2026-11-29; versions & channels:
> [`../../../releases.md`](../../../releases.md)).
> Production stack & commands: [`web-stack-and-ops.md`](web-stack-and-ops.md) ·
> Route inventory: [`../../../pages/web/index.md`](../../../pages/web/index.md).

## Verified Architecture & Asset Metrics

- **Content & Schema:** 8 PocketBase migrations covering `users`, `staff`,
  `platforms` (Mostaql, Nafezly, Upwork, Hareef), `interest_topics`,
  `lesson_topics`, `experience_levels`, 6 published Arabic lessons (24
  chapters, 920s total), `app_releases`, `release_artifacts`, and
  `contact_messages`.
- **Asset Pipeline:** 7 recovered editorial JPEGs converted to 17 responsive
  WebP variants via `sharp` (3,644,021 bytes -> 740,752 bytes total, 79.67%
  reduction); brand icons/OG cards generated from `logo.png`; zero `data:image`
  inline Base64 payloads in `src/`.
- **Client Budgets:** Measured 21,900 bytes JS, 38,649 bytes CSS, 145,356 bytes
  WOFF2; max mobile CLS `0.0265`.
- **Local Test Snapshot (2026-11-29):** `bun run typecheck` pass, `27/27`
  Vitest tests, `242/242` PocketBase DB/security assertions across 60 groups,
  `59/59` Playwright tests, `12/12` WCAG AA axe route scans, `15/15` routes at
  `90/100` local-HTTP SEO.
- **Disclosed Limitations:** `@astrojs/check` lacked official TypeScript 7
  support at delivery time (`tsc --noEmit` + `astro sync/build` + Playwright
  cover type safety); live production domain, TLS, Docker, and external SMTP
  remain operator deployment steps.
