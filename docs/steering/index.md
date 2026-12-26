# Steering Documentation Index

> Two-tier steering suite separating version-stable business/product
> understanding (`perception/`) from engineering architecture, stacks, runtime
> mechanisms, and playbooks (`tech/`), partitioned cleanly by surface
> (`shared`, `desktop`, `mobile`, `admin`, `telegram`, `web`).
> Lifecycle statuses (`shipped (main)` | `canary` | `planned` | `deferred`) are
> governed by [`../releases.md`](../releases.md).

## 1. Perception Tier (`perception/`)

*Business vision, domain models, user capabilities, and product policies.*

- [`perception/index.md`](perception/index.md) — Perception tier router:
  - [`perception/shared/index.md`](perception/shared/index.md) — Core
    multi-source domain, capabilities, and policies shared across hosts
  - [`perception/desktop/index.md`](perception/desktop/index.md) — Windows
    Desktop watcher product scope, morph UX, tray, and v4 analysis
  - [`perception/mobile/index.md`](perception/mobile/index.md) — Android / iOS
    Mobile touch experience and lifecycle scope
  - [`perception/admin/index.md`](perception/admin/index.md) — Admin analytics,
    market health, and operations portal scope
  - [`perception/telegram/index.md`](perception/telegram/index.md) — Telegram
    bot product scope: subscriber onboarding, per-project alerts, Platform API
    v1 consumption
  - [`perception/web/index.md`](perception/web/index.md) — Public website,
    Arabic freelance academy, and download hub scope

## 2. Tech Tier (`tech/`)

*Engineering stacks, repository layout, runtime subsystems, doctrines, and
operational playbooks.*

- [`tech/index.md`](tech/index.md) — Tech tier router:
  - [`tech/shared/index.md`](tech/shared/index.md) — 5-tier `.NET 11` layout,
    pipeline engine (`DiffEngine`, `WorkerPool`, `TokenBucketRateLimiter`), and
    backend-UI contract
  - [`tech/desktop/index.md`](tech/desktop/index.md) — WinUI, bundle extraction
    guard (portable single-file deprecated), watchdog, crash forwarding, and
    WebView2 WAF mint
  - [`tech/mobile/index.md`](tech/mobile/index.md) — MAUI touch parity
    playbook, Android WebView mint, and mobile pixel parity pipeline
  - [`tech/admin/index.md`](tech/admin/index.md) — Blazor Server, DuckDB
    projection, Hangfire single-replica SQLite, Docker, and Railway deployment
  - [`tech/telegram/index.md`](tech/telegram/index.md) — `apps/telegram`
    headless host: `Telegram.Bot` import wall, long-polling transport, Platform
    API v1 client, `telegram.sv{N}.db` schema
  - [`tech/web/index.md`](tech/web/index.md) — Astro SSR, PocketBase, Bun
    tooling, TypeScript 7 verification, and production ops
