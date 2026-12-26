# Environment SSOT — modes, capabilities, seams, and enforcement

**Status:** Accepted (implemented repo-wide on `feat/telegram`)
**Scope:** every surface — `apps/admin`, `apps/web`, `apps/telegram`,
`apps/desktop`, `apps/mobile`, `packages/`, `capabilities/`, `runtime/`,
`sources/`, `tools/`

## Problem

Environment handling was scattered: seven `Environment.GetEnvironmentVariable`
call sites in `Program.cs`,
a redundant `AddEnvironmentVariables` binding, no `.env` loader for the
telegram bot (the documented
workflow was broken), no boot validation (a missing `BOT_TOKEN` failed lazily
at first transport
resolve), 71 raw loopback literals, and dev/test hooks (`MOSTAQLK_DB_LATENCY`,
`MOSTAQLK_COOKIE_*`,
`MOSTAQLK_DIAG_*`, …) compiled into shipping binaries with no mode guard.
Environment bugs are silent;
the only reliable fix is to make violations machine-detectable, then migrate
until the detector is quiet.

## Decisions

### 1. One canonical mode variable per exposure class

- **`MOSTAQLK_ENV`** is the project-scoped canonical mode variable for every
  .NET surface and shared tier.
- **`apps/web` keeps `APP_ENV`** as its surface mode var (Astro/`astro:env`
  vocabulary); `mode.ts` maps
  it onto the same semantics.
  `NODE_ENV`/`ASPNETCORE_ENVIRONMENT`/`DOTNET_ENVIRONMENT` remain
  **toolchain-owned** — never repurposed, never overwritten. The mode maps *to*
  them deliberately:
  `staging` maps to `production` in the Node vocabulary (there is no
  `NODE_ENV=staging`).
- Accepted aliases live at the parsing boundary only: `dev|development|local`,
  `test|tests`,
  `staging|stage|stg`, `prod|production`. Two names never denote two modes.

### 2. Mode names: `dev | test | staging | production`

A closed set; a new mode is added only when it changes at least one capability
or runtime rule.

### 3. Capability matrix, not mode comparisons

Call sites ask `EnvironmentShorthands.CanUseDevShortcuts()` /
`CanUseTestMocks()` /
`CanUseLocalSeededData()` / `ShouldRateLimitAuth()` / `AllowLoopbackOrigins()`
/
`UseSecureCookies()` — never `mode == "dev"`. The matrix lives in exactly one
place:
`EnvironmentCapabilities.For(mode)`
(`packages/MostaqlK.Foundation/Core/Environment/`).

| Capability                                                            | dev | test | staging | production |
| --------------------------------------------------------------------- | --- | ---- | ------- | ---------- |
| `IsProductionBehavior`                                                | –   | –    | ✓       | ✓          |
| `CanUseDevShortcuts` (dev-login, preview flags, debug overlays)       | ✓   | ✓    | –       | –          |
| `CanUseTestMocks` (fake outbox, fake tokens, fixture hooks)           | ✓   | ✓    | –       | –          |
| `CanUseLocalSeededData` (fixture feeds, seeded DBs, `MOSTAQLK_E2E_*`) | ✓   | ✓    | ✓       | –          |
| `ShouldRateLimitAuth`                                                 | –   | –    | ✓       | ✓          |
| `ShouldExposeErrorDebug`                                              | ✓   | ✓    | –       | –          |
| `AllowLoopbackWildcardCors`                                           | ✓   | ✓    | –       | –          |
| `AllowLoopbackOrigins` (loopback API/upstream URLs)                   | ✓   | ✓    | –       | –          |
| `UseSecureCookies`                                                    | –   | –    | ✓       | ✓          |

Recorded owner decisions behind the matrix: dev shortcuts **and** test mocks
are allowed in dev and
test; seeded/fixture data is allowed in dev, test, and *local* staging
rehearsal — never production.

### 4. The core module is pure

`packages/MostaqlK.Foundation/Core/Environment/` contains the mode model,
capability matrix,
variable registry, loopback/cookie rules, business identity, violation codes,
and shorthands. It
performs **no OS/env reads itself** — `ProcessEnvironment` is the single
raw-read seam and
`EnvironmentValidator` takes already-read values, so the same logic runs in
server, browser-adjacent,
native shell, and test hosts. It is classified a *system boundary* in
`docs/TYPES_CATALOG.md`
(env vars are strings by nature; raw CLR types are permitted on its headers).

### 5. One seam per surface; strict validation at boot

| Surface        | Seam                                                                                                                                         | Mode resolution                                                                                   | Boot validation                                                                        |
| -------------- | -------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- |
| admin          | `Configuration/AdminEnvironment.cs` + `DotEnvLoader` (`.env` → process env wins; DotNetEnv `NoClobber`)                                      | `MOSTAQLK_ENV` → `ASPNETCORE_ENVIRONMENT` map (unknown host names → production)                   | `EnvironmentValidator.ThrowIfInvalid` over the process env, surfaces `admin`,`runtime` |
| telegram       | `Configuration/TelegramEnvironment.cs` (`.env` auto-load via DotNetEnv `NoEnvVars` dictionary — process env never mutated, process env wins) | `MOSTAQLK_ENV` → inferred (loopback API URL ⇒ dev, remote ⇒ production)                           | strict validation, surfaces `telegram`                                                 |
| web            | `src/lib/env/mode.ts` + `scripts/env.mjs` (build/test scripts) + `astro:env` schema                                                          | `APP_ENV` (mapped to the same semantics)                                                          | astro schema validation at build/boot                                                  |
| desktop/mobile | `EnvironmentHostMode.Initialize(isDebugBuild:)` in `MauiProgram`                                                                             | `MOSTAQLK_ENV` where readable; DEBUG ⇒ dev, Release ⇒ production (shells cannot read process env) | capability context established before any hook can fire                                |
| shared tiers   | `ProcessEnvironment` (the only raw env read in `packages/`, `runtime/`, `sources/`, `capabilities/`)                                         | ambient `EnvironmentContext` set by the host                                                      | n/a — hosts own boot                                                                   |

Strictness rules enforced by `EnvironmentValidator` + the registry:
required-in-mode variables have
no default and no fallback literal; empty string is missing; loopback upstream
URLs are forbidden in
production (and in staging except the `web` surface, which may rehearse
locally); violations carry
codes `ENV-001`…`ENV-006` and name variables, never secret values.

### 6. The registry is the SSOT for names

`EnvironmentRegistry.All` declares every variable: key, exposure
(`ServerSecret`/`ServerConfig`/
`ClientPublic`/`BuildOnly`/`SystemReadOnly`), loading phase, owner surfaces,
required-in modes,
value schema, and default. `EnvironmentVariableNames` holds the constants —
call sites reference
constants, never re-typed literals. `.env.example` templates and the Astro
`envField` schema are
checked against the registry by the `env-drift` gate.

### 7. Enforcement gates (ParserTests)

- **`EnvironmentSeamGate`** — raw `Environment.Get/SetEnvironmentVariable` and
  `AddEnvironmentVariables` are confined to sanctioned seams/boundaries; a
  named ratchet-debt list
  (currently empty) fails on stale entries so debt can only shrink.
- **`EnvironmentHygieneGate`** — three rules: `RAW_LOOPBACK_OR_PORT_LITERAL`
  (loopback literals only
  in the env module/seams/allowlist), `UNGUARDED_NON_PROD_HOOK` (files naming
  hook vars must route
  through `ProcessEnvironment` + capability checks), `ENV_DRIFT`
  (`.env.example` + astro schema keys
  must be registry-declared).
- **`FeatureFlagGate`** — `MOSTAQLK_FF_*` literals confined to
  `FeatureFlags`/evaluator/tests and
  `EnvironmentVariableNames` (the env-name SSOT).
- Both gates carry anti-vacuity scan floors and are registered in
  `docs/architecture/testing/test-ring-manifest.json`.

## Consequences

- Dev/test hooks (`MOSTAQLK_DB_LATENCY`, `MOSTAQLK_COOKIE_*`,
  `MOSTAQLK_DIAG_*`, `MOSTAQLK_NO_*`,
  `MOSTAQLK_TRACE_FEED`, `MOSTAQLK_TEST_RADAR_FAULT`, `MOSTAQLK_E2E_*`) now
  require both the env var
  **and** a capability-permitting mode — they cannot fire in production even if
  set.
- The admin E2E fixture seam (`MOSTAQLK_E2E_FIXTURE_PATH`) requires
  `CanUseLocalSeededData` plus,
  under production-behavior modes, the explicit `MOSTAQLK_E2E_ALLOW_FIXTURE=1`
  opt-in; production
  refuses outright.
- `MOSTAQLK_TEST_DATA_ROOT` remains owned solely by `ChannelIdentity` (now read
  via
  `ProcessEnvironment`); `ProfileCrawlContract` enforces single-owner reads.
- Business literals route through `EnvironmentBusiness`/`ChannelIdentity` — the
  identity gate keeps
  `"MostaqlK"` in exactly one file.

## References

- Module: `packages/MostaqlK.Foundation/Core/Environment/` (one role per file)
- Gates: `apps/admin/tools/ParserTests/EnvironmentSeamGate.cs`,
  `EnvironmentHygieneGate.cs`
- Tests: `apps/admin/tests/MostaqlK.Engine.Tests/EnvironmentModuleTests.cs`,
  `apps/telegram/tests/MostaqlK.Telegram.Tests/TelegramEnvironmentTests.cs`
- Typing boundary classification: `docs/TYPES_CATALOG.md` (System Boundaries
  table)
