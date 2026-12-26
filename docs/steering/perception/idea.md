# MostaqlK — Product Idea

> Plain-language definition of what MostaqlK is, who it serves, what platforms
> it covers, and what it deliberately excludes.
> See [`../../releases.md`](../../releases.md) for what ships on `main` vs
> `canary`, and [`index.md`](index.md) for surface-level domain specs.

## Problem

Freelancers on Arabic freelance marketplaces compete on response speed:
submitting an early, well-targeted proposal significantly raises win
probability. Marketplaces provide neither public real-time APIs nor
desktop/mobile real-time project alerts tailored to a freelancer's personal
bidding profile. Manually refreshing feeds misses opportunities and wastes
attention.

## Product Statement

**MostaqlK** is a multi-surface freelance market intelligence and
opportunity-monitoring platform built around local-first privacy and zero cloud
lock-in for the user's personal client:

- **Desktop (`apps/desktop` Windows)** & **Mobile (`apps/mobile`
  Android/iOS):** Tray-resident / mobile real-time watcher monitoring
  `mostaql.com` and `nafezly.com`, enriching listings into local SQLite + FTS5,
  notifying the user within strict per-source rate budgets, and analyzing
  project winnability against the user's own profile.
- **Admin Workbench (`apps/admin`):** Blazor Server operations and market
  analytics portal (SQLite + DuckDB projections + Hangfire jobs) tracking
  market health, fill rates, skill demand, timing heatmaps, and abuse signals.
- **Web & Academy (`apps/web`):** Standalone Arabic-first Astro SSR public
  website, learning academy, authenticated editor studio, and verified desktop
  release download hub backed by PocketBase.

## Core Idea (Two-Tier Pipeline)

Every monitored source shares one rate budget across two request tiers:

1. **Listing Poll:** Fetch the project listing on a safe per-source cadence
   (`SourceCadence.ClampPollInterval`), extract IDs and summary metadata, and
   diff against committed DB rows and in-memory in-flight items (`DiffEngine`).
2. **Detail Enrichment:** Drain new items FIFO via a bounded `WorkerPool` and
   `TokenBucketRateLimiter`, fetch full details (with optional session cookie
   or one-time WAF token mint), store atomically in SQLite, and dispatch
   notifications.

## Explicit Inclusions

- Local-first client archive (SQLite + FTS5) with no mandatory cloud account
  for the watcher app.
- Strict Open/Closed per-source isolation (`ISourceDescriptor` /
  `ISourceModule`): each source owns its URLs, brand tokens, currency
  placement, rate ceiling, selectors, capability manifest, and lexicon.
- Personalization & competitor analysis relative to the freelancer's own
  profile (`WinnabilityEngine`, `ProfileCompletenessEngine`, `bidders` /
  `performer` analysis) stated strictly as facts (`حقائق — لا توصيات`).

## Explicit Exclusions (Non-Goals)

- **No auto-bidding or automated proposal submission.** MostaqlK discovers,
  enriches, and evaluates opportunities; the user bids directly on the target
  platform.
- **No store-and-revisit mutability in the client archive.** Once a project is
  committed (`INSERT OR IGNORE`), the watcher spends its rate budget
  discovering new opportunities rather than re-polling closed rows (only shared
  `owners` stats refresh on new encounters).
- **No unified cross-source project feed.** Each source preserves its full
  visual identity, schema, and logic via source morphing.
- **No live server sync between Admin and Desktop/Mobile.** Both hosts run
  independently and share deterministic domain logic by compiling the shared
  `.NET 11` tier assemblies.
