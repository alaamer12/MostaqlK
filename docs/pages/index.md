# MostaqlK Pages & Screens Universe

> Complete route and screen inventory across all four runnable surfaces: **Desktop** (`apps/maui` Windows), **Mobile** (`apps/maui` Android/iOS), **Admin** (`apps/admin` Blazor Server), and **Web** (`apps/web` Astro SSR).
> Lifecycle statuses (`shipped (main)` | `canary` | `planned` | `deferred`) follow [`../releases.md`](../releases.md). Visual mockups live under [`../../design/index.md`](../../design/index.md).

## Shard Indexes

| Surface | Index | Screens / Routes | Primary Status |
|---|---|---|---|
| **Desktop (`apps/maui`)** | [`desktop/index.md`](desktop/index.md) | 10 screens (`projects`, `project-details`, `settings`, `settings-shapes`, `profile`, `bidders`, `performer-profile`, `onboarding`, `about`, `notifications-flyout`) | `shipped (main)` (v1/v3 core) + `canary` (v4 surfaces & D41 chrome) |
| **Mobile (`apps/maui`)** | [`mobile/index.md`](mobile/index.md) | 8 screens (`dashboard`, `projects`, `project-details`, `search`, `more`, `profile`, `settings`, `about`) | `canary` (touch layouts & v4 profile/multi-source spec) |
| **Admin (`apps/admin`)** | [`admin/index.md`](admin/index.md) | 12 live routes + 2 deferred (`/admin/parity`, `/admin/abuse`) | `canary` |
| **Web (`apps/web`)** | [`web/index.md`](web/index.md) | 30+ SSR routes (marketing, academy, accounts, studio, legal, system errors) | `canary` |

## Exclusions & Redirects

| Surface | Path / Screen | Disposition | Reason |
|---|---|---|---|
| Desktop / Mobile | Add/Remove Source UI | **excluded** | Sources are compile-time modules (`ISourceModule`); Settings toggles enablement only (`D2`) |
| Desktop / Mobile | In-app Auth / Bidding Form | **excluded** | Local-first watcher; optional cookies enable enrichment/session probe only (`D9`) |
| Desktop | Unified Multi-Source Feed | **excluded** | Each source owns an isolated visual/data identity via SourceMorph (`D1`) |
| Desktop | `performer-profile?profile=true` | **excluded** | Competitor dossier is strictly viewer-neutral (`R1` / `R5.5`) |
| Desktop | Unanalyzed bidders row (`13 متقدماً لم يُحلَّل`) | **excluded** | Rivals resolve as one batch (`D43` / `R4.13`) |
| Admin | `/admin` (root `Index.razor`) | **redirect -> `/admin/overview`** | Default landing entry |
| Web | `/pricing`, `/blog/*` | **excluded** | Free launch academy with no authored blog yet |

## Cross-Screen States

| State | Desktop | Mobile | Admin | Web |
|---|---|---|---|---|
| **Loading** | `ShimmerBox` skeletons (`Provisional` snapshot) | Skeleton / shimmer cards | `AdminLoadingState` prerender guard | Native SSR HTML first packet (zero SPA spinner) |
| **Empty / Unwarmed** | `LabelWithSubText` + onboarding CTA | Empty illustration + CTA | Empty disclosure (`AdminPageFilters`) | Filter empty state (`noindex`) |
| **Error / Stale** | `Broken` snapshot + retry + `LabelWithSubText` | Error banner + retry | Error banner + circuit-loss warning | `/401`, `/403`, `/404`, `/500`, `/offline`, `/maintenance` |
| **Reduced Motion** | Instant morph, static Today badge, static shimmer | Reduced transitions | Standard CSS | `@media (prefers-reduced-motion)` |
