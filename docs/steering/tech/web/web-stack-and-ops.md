# Web Stack, Architecture & Production Deployment (`apps/web`)

> Technical stack, PocketBase integration, security rules, and production
> build/run order for `apps/web`.
> Web ADRs:
> [`../../../decisions/adr/web/index.md`](../../../decisions/adr/web/index.md)
> · Web routes: [`../../../pages/web/index.md`](../../../pages/web/index.md).

## 1. Runtime & Architecture

- **Framework:** Astro (`output: "server"`) with `@astrojs/node` standalone
  adapter (`bun@1.4.4`, Node `>=22.23.4`, TypeScript `7.0.2` strictest mode).
  Zero client SPA hydration; public pages render complete HTML on the first
  packet with native forms and Astro Actions.
- **Database:** Bundled PocketBase `0.40.6` (`apps/web/pocketbase/`), ordered
  JS migrations (`pb_migrations/`), validation hooks
  (`pb_hooks/validation.pb.js`), and generated typed client
  (`bun run db:typegen` -> `src/lib/pocketbase/generated.ts`).
- **Component & Style Structure:** PVC separation
  (`Pages -> Views -> Renditions -> Components`), SCSS 6-layer cascade
  (`_values` -> `_tokens` -> `_vocabulary` -> `system/` -> `features/` ->
  `global.scss`), and WOFF2 self-hosted fonts (`El Messiri Variable`,
  `Almarai`) with `font-display: optional`.
- **Auth & Security:** Separate `users` and `staff` collections, server-side
  PocketBase auth stored in HMAC-signed HttpOnly cookies
  (`__Host-mostaqlk_session` behind HTTPS), CSRF tokens, honeypot + rate
  limiting on `/contact`, and `marked` + `isomorphic-dompurify` Markdown
  sanitization.

## 2. Build & Verification Order (`apps/web/`)

```sh
bun install --frozen-lockfile
bun run db:install
bun run db:migrate
bun run db:typegen
bun run assets:recover
bun run assets:brand
bun run typecheck
bun run test          # Vitest unit + source-architecture tests
bun run test:db       # Isolated PocketBase integration suite
bun run build         # astro sync && astro build
bunx playwright test  # E2E + axe WCAG checks
```

## 3. Production Operations

- Run PocketBase bound strictly to loopback/private interface
  (`PB_HTTP=127.0.0.1:8090`, persistent `pb_data`) and Astro standalone server
  behind HTTPS reverse proxy (`bun run start` prewarms public reads and
  sanitizer).
- Supply runtime secrets (`SITE_URL`, `PB_URL`, `SESSION_SECRET`, `SMTP_*`,
  `PB_SUPERUSER_*`) through the service manager (Astro Node adapter does not
  auto-load `.env` files in production).
- Always stop PocketBase cleanly before backing up or restoring `pb_data/`.
