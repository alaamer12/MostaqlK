# Changelog

All notable changes to this project will be documented in this file.

The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Environment SSOT: `src/lib/env/mode.ts` exposes the shared mode/capability
  helpers
  (`APP_ENV` maps onto the canonical `dev|test|staging|production` semantics);
  `scripts/env.mjs` is the single raw-env seam for all build/dev/test scripts
  and
  `playwright.config.ts` (no scattered `process.env` reads outside it). Every
  `.env.example` key and `astro:env` schema field is registry-declared and
  drift-checked
  by the `env-hygiene` ParserTests gate. ADR:
  `docs/decisions/environment-ssot.md`.

### Fixed

- `source-structure.test.ts` unit-registry guard now reads `docs/units/web.md`
  (the
  per-app catalog) instead of the retired flat `docs/UNITS.md` section — stale
  since the
  docs reorganization.

## [1.0.0]

### Added (1)

- Standalone Arabic-first MostaqlK academy and Windows app download website,
  backed by PocketBase and an authenticated editor studio. (First tracked
  entry; recorded in the pre-split monorepo CHANGELOG under the
  `1.0.4.dev3`…`dev8` wave.)
