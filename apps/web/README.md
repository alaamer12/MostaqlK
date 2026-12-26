# MostaqlK Web & Academy (`apps/web`)

The standalone Arabic-first Astro SSR web application and academy, backed by a
bundled PocketBase runtime (`apps/web/pocketbase/`).

**Version:** semver in `package.json`; release history:
[`CHANGELOG.md`](CHANGELOG.md) (this directory). Docs:
[`../../docs/steering/tech/web/index.md`](../../docs/steering/tech/web/index.md)
· Routes: [`../../docs/pages/web/index.md`](../../docs/pages/web/index.md).

## Quick Start

From the repository root:

```powershell
.\start.ps1 db     # Start PocketBase (http://127.0.0.1:8090)
.\start.ps1 web    # Start Astro dev server (http://127.0.0.1:4321)
```

Or directly inside `apps/web/`:

```sh
bun install
cp .env.example .env
bun run db:install
bun run db:migrate
bun run db:typegen
bun run db:serve
bun run dev
```

## Directory Layout

- `src/` — Astro pages, actions, components, layouts, repositories, styles, and
  UI primitives
- `public/` — Static assets, icons, and web manifest
- `pocketbase/` — Local PocketBase runtime (`bin/`, `data/`, `hooks/`,
  `migrations/`)
- `scripts/` — Bun/Node lifecycle scripts (`pocketbase.mjs`,
  `install-pocketbase.mjs`, `generate-types.mjs`, `superuser.mjs`,
  `test-pocketbase.mjs`)
- `tests/` — Vitest unit tests (`unit/`), Playwright E2E (`e2e/`), and
  PocketBase contract tests (`db/`)
- `.env.example` — Environment variable template for `SITE_URL`, `PB_URL`,
  `SESSION_SECRET`, and `SMTP_*`

## Scripts

- `bun run test` — Run Vitest unit tests
- `bun run test:db` — Run PocketBase integration tests
- `bun run test:e2e` — Build and run Playwright E2E tests
- `bun run build` — Run `astro sync && astro build`
- `bun run db:superuser <email> <password>` — Create/update a local PocketBase
  superuser
