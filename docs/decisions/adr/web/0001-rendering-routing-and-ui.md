# ADR 0001 — Hybrid Rendering, Routing, and UI Composition

Status: Accepted. Date: 2026-11-27.

## Context

The site mixes editorial public pages, database-backed learning content,
personalized accounts, staff CRUD, native forms, and small interactive
controls. The mockups are client-heavy simulations, but the delivery requires
first-packet SEO, minimal JavaScript, real authorization, and no unnecessary
SPA.

## Decision

1. Use Astro 7 with the Node production adapter.
2. Keep Astro's static-by-default/hybrid behavior. Prerender truly static
   editorial/legal/system content. Use SSR for database-backed public
   catalog/watch/download pages and every personalized/studio route.
3. Render primary content and metadata on the server. Hydrate only controls
   that need browser behavior: filters, guest progress, media controls,
   password visibility, navigation disclosures, and form feedback.
4. Use native HTML forms and typed Astro Actions for mutations, with
   server-rendered feedback and no-JS fallback.
5. Use file-based routes from `page-inventory.md`. No hash-only navigation and
   no catch-all client router.
6. Route files are thin Pages. A route-level View may resolve dynamic data and
   metadata, then compose nested Views/Renditions.
7. Apply PVC: Pages compose Views; Views alone consult facts and select
   Renditions; Components deliver purpose; Decorations support; UI Elements
   stay feature-blind.
8. Use middleware/route guards for session and staff boundaries, while
   Actions/repositories/collection rules enforce authorization again at the
   operation.
9. Private/system routes emit `noindex,nofollow`; public routes use one
   metadata funnel.

## Alternatives Considered

| Option                           | Benefit                                             | Cost                                                         | Verdict                         |
| -------------------------------- | --------------------------------------------------- | ------------------------------------------------------------ | ------------------------------- |
| Fully static SSG                 | Simple cache/CDN story                              | Build-time DB dependency, stale content, no real auth/studio | Rejected as the whole-app model |
| Fully SSR Node                   | Uniform data freshness                              | More runtime load, loses useful static editorial pages       | Accepted only where needed      |
| Client SPA                       | Rich client state                                   | Poor first packet, unnecessary JS, auth/SEO complexity       | Rejected                        |
| Hybrid Astro + selective islands | Native HTML/SEO, minimal JS, real server operations | Requires deliberate route/data boundaries                    | Selected                        |

## Consequences

- Public DB routes require PocketBase availability at request time or a
  deliberate safe error branch.
- Static legal/system pages can be cached aggressively but must be rebuilt when
  policy/config changes.
- Session-aware shell data must not be cached across users.
- Dynamic metadata needs a route-level View or equivalent server loader that
  preserves PVC's fact seam.
- More server runtime configuration is required than a static export.

## Verification

- Raw HTML contains metadata/content for every indexable route.
- Disabled-JS browser can read public content and submit core forms.
- No whole-page hydration gate exists.
- Private routes are SSR/noindex and cannot be prerendered with user data.
- Production Node adapter serves all SSR routes and health checks.
- TypeScript 7 compiler and Astro/Sass build pass under recorded runtime
  versions.
