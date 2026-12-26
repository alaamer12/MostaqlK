# MostaqlK Pages

Complete route-mirroring page universe across all four surfaces: **Desktop**
(`apps/desktop` Windows), **Mobile** (`apps/mobile` Android/iOS), **Admin**
(`apps/admin` Blazor Server), and **Web & Academy** (`apps/web` Astro SSR).
Every page lives once in this tree; lifecycle rollout channels (`main` vs
`canary`) are tracked in [`../releases.md`](../releases.md) and prototypes in
[`../../design/index.md`](../../design/index.md).

## Main

### Desktop (`apps/desktop` Windows · [`desktop/index.md`](desktop/index.md))

- [Projects Feed](desktop/projects.md) — `/projects` · main · public (local) ·
  confirmed · source-morphed feed, `SourceRail`, `PipelineRadar`,
  `TodayStatCard`, search/filter trigger
- [Project Details](desktop/project-details.md) — `/project-details/[id]` ·
  main · public (local) · confirmed · decision strip, skills, gated executor &
  owner cards
- [Settings](desktop/settings.md) — `/settings` · main · public (local) ·
  confirmed · two-band continuous settings (`النظام` + `المنصة` + `الإجراءات`)
- [Personal Profile](desktop/profile.md) — `/profile` · main · public (local) ·
  confirmed · per-source user profile form, snapshot read-back cards,
  completeness ring
- [Project Bidders](desktop/bidders.md) — `/bidders` · main · public (local) ·
  inferred (v4 design spec ready, UI unbuilt) · batch rival table & threat
  distribution
- [Performer Dossier](desktop/performer-profile.md) — `/performer-profile` ·
  main · public (local) · inferred (v4 design spec ready, UI unbuilt) · neutral
  rival dossier
- [About](desktop/about.md) — `/about` · main · public (local) · confirmed ·
  version, channel diagnostics, log folder link

### Mobile (`apps/mobile` Android / iOS · [`mobile/index.md`](mobile/index.md))

- [Mobile Dashboard](mobile/dashboard.md) — `/dashboard` · main · public
  (local) · confirmed · primary `الرئيسية` tab with `ScraperPowerButton`, daily
  counters, recent scans
- [Mobile Projects Feed](mobile/projects.md) — `/projects` · main · public
  (local) · confirmed · touch card feed, horizontal chips, swipe actions
- [Mobile Project Details](mobile/project-details.md) — `/project-details/[id]`
  · main · public (local) · confirmed · 3-row sticky detail view without
  `BottomNavigationView`
- [Mobile Search](mobile/search.md) — `/search` · main · public (local) ·
  confirmed · sticky search, keyword chips, RTL right-slide filter drawer
- [Mobile More & Settings](mobile/more.md) — `/more` · main · public (local) ·
  confirmed · grouped accordion settings cards & platform switches (also hosts
  Mobile Settings)
- [Mobile Profile](mobile/profile.md) — `/profile` · main · public (local) ·
  confirmed · mobile user profile form & completeness gauge
- [Mobile About](mobile/about.md) — `/about` · main · public (local) ·
  confirmed · `MobileVersion`, build metadata, terms/privacy links

### Admin Workbench (`apps/admin` Blazor Server · [`admin/index.md`](admin/index.md))

- [Admin Overview](admin/overview.md) — `/admin/overview` · main · protected ·
  confirmed · market pulse KPIs, ingestion volume, platform shares
- [Admin Lifecycle](admin/lifecycle.md) — `/admin/lifecycle` · main · protected
  · confirmed · status funnel, proposal velocity, Kaplan-Meier survival curves,
  latent hire audit
- [Admin Economics](admin/economics.md) — `/admin/economics` · main · protected
  · confirmed · posted GMV, budget migration, fair rate estimator, connects
  spend
- [Admin Skills](admin/skills.md) — `/admin/skills` · main · protected ·
  confirmed · skill opportunity matrix, momentum, bundle price lift
- [Admin Clients](admin/clients.md) — `/admin/clients` · main · protected ·
  confirmed · hiring cohorts, segment mix, supervised/escrow lift
- [Admin Freelancers](admin/freelancers.md) — `/admin/freelancers` · main ·
  protected · confirmed · bidder quality mix and specialist response speed
- [Admin Timing](admin/timing.md) — `/admin/timing` · main · protected ·
  confirmed · intraday/weekday heatmap and payday cycle
- [Admin Content](admin/content.md) — `/admin/content` · main · protected ·
  confirmed · attachment lift, length premium, keyword signals
- [Admin Scoring](admin/scoring.md) — `/admin/scoring` · main · protected ·
  confirmed · opportunity sniper queue and fill calibration
- [Admin Telemetry](admin/telemetry.md) — `/admin/telemetry` · main · protected
  · confirmed · parser DOM drift, Hangfire job runs, source health
- [Admin Settings](admin/settings.md) — `/admin/settings` · main · protected ·
  confirmed · worker/rate budgets, CookieVault, Parquet exports, DuckDB rebuild

### Web & Academy (`apps/web` Astro SSR · [`web/index.md`](web/index.md))

- [Web Landing](web/_.md) — `/` · main · public · confirmed · Arabic-first
  landing hero, platform selector, lesson previews, download bridge
- [About](web/about.md) — `/about` · main · public · confirmed · brand story,
  monitored platforms boundary, content principles
- [Academy Lessons Catalog](web/lessons.md) — `/lessons` · main · public
  (`?filter` = `noindex`) · confirmed · searchable, filterable SSR lesson
  catalog
- [Watch Lesson](web/watch/[slug].md) — `/watch/[slug]` · main · public ·
  confirmed · sanitized Markdown lesson, chapters, media, learner bookmarks
- [Download Desktop App](web/download.md) — `/download` · main · public ·
  confirmed · verified Windows desktop EXE/ZIP releases + SHA-256 checksums
- [FAQ](web/faq.md) — `/faq` · main · public · confirmed · 15 Q&As with
  `FAQPage` JSON-LD and no-JS disclosures
- [Learner Sign In](web/signin.md) — `/signin` · main · public (`noindex`) ·
  confirmed · cookie-backed learner login
- [Learner Sign Up](web/signup.md) — `/signup` · main · public (`noindex`) ·
  confirmed · new learner registration
- [Learner Profile](web/profile/_.md) — `/profile` · main · private (`noindex`)
  · confirmed · learner profile summary and preferences
- [Learner History & Bookmarks](web/profile/history.md) — `/profile/history` ·
  main · private (`noindex`) · confirmed · watch history and saved bookmarks
- [Learner Security](web/profile/security.md) — `/profile/security` · main ·
  private (`noindex`) · confirmed · password update and account security
- [Admin Login](admin/account/login.md) — `/admin/account/login` · main ·
  public (`noindex`) · confirmed · operator ASP.NET Identity cookie login +
  throttle
- [Editor Studio Home](web/studio/_.md) — `/studio` · main · protected
  (`noindex`, `staff`) · confirmed · staff dashboard for lessons, taxonomy, and
  releases
- [Studio Sign In](web/studio/signin.md) — `/studio/signin` · main · public
  (`noindex`) · confirmed · isolated staff authentication
- [Studio Taxonomy](web/studio/taxonomy.md) — `/studio/taxonomy` · main ·
  protected (`noindex`, `staff`) · confirmed · lesson categories and tags
- [Studio Lessons Manager](web/studio/lessons/_.md) — `/studio/lessons` · main
  · protected (`noindex`, `staff`) · confirmed · draft/published lessons table
- [Create Studio Lesson](web/studio/lessons/new.md) — `/studio/lessons/new` ·
  main · protected (`noindex`, `staff`) · confirmed · new lesson composer
- [Edit Studio Lesson](web/studio/lessons/[id].md) — `/studio/lessons/[id]` ·
  main · protected (`noindex`, `staff`) · confirmed · edit lesson chapters &
  publish state
- [Studio Releases Manager](web/studio/releases/_.md) — `/studio/releases` ·
  main · protected (`noindex`, `staff`) · confirmed · desktop release inventory
- [Create Studio Release](web/studio/releases/new.md) — `/studio/releases/new`
  · main · protected (`noindex`, `staff`) · confirmed · register EXE/ZIP
  artifacts and checksums
- [Edit Studio Release](web/studio/releases/[id].md) — `/studio/releases/[id]`
  · main · protected (`noindex`, `staff`) · confirmed · edit release metadata &
  visibility

## Secondary (`apps/web`)

- [Contact](web/contact.md) — `/contact` · secondary · public · confirmed ·
  CSRF/honeypot/rate-limited support & recovery form
- [Privacy Policy](web/privacy.md) — `/privacy` · secondary · public ·
  confirmed · web privacy disclosure and local-first client boundary
- [Terms of Service](web/terms.md) — `/terms` · secondary · public · confirmed
  · academy usage rules and disclaimers
- [Cookie Policy](web/cookies.md) — `/cookies` · secondary · public · confirmed
  · strictly necessary session and preference cookies
- [Delete Account](web/account/delete.md) — `/account/delete` · secondary ·
  private (`noindex`) · confirmed · re-authenticated learner account deletion

## Complementary

- [Desktop Onboarding](desktop/onboarding.md) — `/onboarding` · complementary ·
  public (local) · confirmed · family: `onboarding` · 6-step wizard, platform
  switches & interest chips
- [Mobile Onboarding](mobile/onboarding.md) — `mobile://onboarding` ·
  complementary · public (local) · confirmed · family: `onboarding` · 6-step
  wizard on `WelcomePage`, platform switches & interest chips
- [Settings Shapes Gallery](desktop/settings-shapes.md) — `/settings-shapes` ·
  complementary · public (local) · confirmed · family: `parity-harness` ·
  dev-only `--default-page=settings-shapes` gallery
- [Learner Onboarding](web/onboarding.md) — `/onboarding` · complementary ·
  private (`noindex`) · confirmed · family: `onboarding` · post-signup platform
  & topic selector
- [Forgot Password](web/forgot-password.md) — `/forgot-password` ·
  complementary · public (`noindex`) · confirmed · family: `auth-recovery` ·
  support-assisted password recovery guidance
- [Unauthorized (401)](web/401.md) — `/401` · complementary · public
  (`noindex`) · confirmed · family: `http-error`
- [Forbidden (403)](web/403.md) — `/403` · complementary · public (`noindex`) ·
  confirmed · family: `http-error`
- [Not Found (404)](web/404.md) — `/404` · complementary · public (`noindex`) ·
  confirmed · family: `http-error`
- [Server Error (500)](web/500.md) — `/500` · complementary · public
  (`noindex`) · confirmed · family: `http-error`
- [Maintenance Mode (503)](web/maintenance.md) — `/maintenance` · complementary
  · public (`noindex`) · confirmed · family: `maintenance` · zero-DB 503 page
- [Offline Recovery](web/offline.md) — `/offline` · complementary · public
  (`noindex`) · confirmed · family: `connectivity-loss`
- [Session Expired](web/session-expired.md) — `/session-expired` ·
  complementary · public (`noindex`) · confirmed · family: `session-gate`

## Exclusions

| Surface          | Route / Screen                               | Kind             | Decision            | Reason                                                                                       | Revisit when                              |
| ---------------- | -------------------------------------------- | ---------------- | ------------------- | -------------------------------------------------------------------------------------------- | ----------------------------------------- |
| Admin            | `/admin/parity`                              | main             | **deferred**        | No Razor page built yet; parity matrix lives in Core `CapabilityEvaluator.BuildParityReport` | When operator parity UI phase opens       |
| Admin            | `/admin/abuse`                               | main             | **deferred**        | No Razor page built yet; AASE scoring remains analytics/capabilities scope                   | When dedicated abuse review UI is built   |
| Mobile           | `/settings`                                  | main             | **owned-elsewhere** | Mobile Settings hosts directly inside `/more` (`SettingsPanelMobileLayout`)                  | Only if Mobile splits Settings from More  |
| Desktop / Mobile | Add/Remove Source UI                         | main             | **excluded**        | Sources are compile-time `ISourceModule` assemblies (`D2`)                                   | Never unless dynamic plugin sources added |
| Desktop / Mobile | In-app Auth / Bid Form                       | main             | **excluded**        | Local-first watcher; cookies enable enrichment/profile reads only (`D9`)                     | Never (core non-goal)                     |
| Desktop          | Unified Multi-Source Feed                    | main             | **excluded**        | Each source preserves full visual/schema identity via SourceMorph (`D1`)                     | Never                                     |
| Desktop          | `performer-profile?profile=true`             | main             | **excluded**        | Competitor dossier is strictly viewer-neutral (`R1` / `R5.5`)                                | Never                                     |
| Web              | `/api/health`, `/robots.txt`, `/sitemap.xml` | endpoint         | **owned-elsewhere** | Machine-readable HTTP/crawler endpoints, not HTML pages                                      | N/A                                       |
| Web              | `/pricing`, `/blog/*`                        | main / secondary | **excluded**        | Free launch academy with no authored editorial blog yet                                      | If paid plans or blog launch              |

## Redirects

| Surface | From                      | To                | Type            | Reason                                       |
| ------- | ------------------------- | ----------------- | --------------- | -------------------------------------------- |
| Admin   | `/` (`Pages/Index.razor`) | `/admin/overview` | router redirect | Authenticated operator default landing route |

## States

- **Desktop `RecentNotificationsFlyout`:** Transient tray/bell popover
  (`NotificationCenterViewModel`) rather than a route; lists unread items for
  the active source and navigates to `ProjectDetails`.
- **Cross-Surface Loading / Empty / Error / Reduced Motion:** Handled inline
  via `SourceFeedStore` (`ShimmerBox`, `Broken` + retry) on MAUI,
  `AdminLoadingState` / `AdminStatePanel` on Admin, and native SSR HTML +
  complementary error routes on Web.
