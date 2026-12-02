# Quality and Deployment Infrastructure Audit

## Audit identity and boundaries

- **Role:** testing/deployment infrastructure auditor.
- **Workspace:** `D:\.Private\MostaqlK-Canary-Blazor`.
- **Snapshot:** commit `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`.
- **Mode:** read-only static discovery. I used Read, Grep, Glob, and read-only Git inspection.
- **Skill used:** `document`; its `SKILL.md`, `write.md`, and `guidelines.md` were read before producing this report.
- **Not executed:** builds, tests, installs, network calls, database reads/writes, deployments, or production operations. Consequently, this report establishes what the repository defines and attempts to verify, not whether any command currently succeeds.
- **Security:** no cookie, secret, DSN value, credential, or user database row is reproduced. Sensitive values encountered in source are described only by purpose/location.

The untracked `docs/requirements/` tree describes a future Blazor/cloud architecture. It is not the shipped implementation. This audit treats it as the requested target and reports the distance between target and snapshot without selecting an architecture for the parent.

## Executive assessment

The repository has meaningful quality infrastructure, but not a complete or consistently enforced validation system.

What exists:

- Two real custom executable harnesses run in CI: `ParserTests` and `CrashPathTests`.
- A real synthetic SQLite migration harness.
- A Roslyn-based error-handling audit, although it always returns zero.
- A manual live scraper diagnostic/stress probe.
- A Windows Appium/NUnit suite with **43 real `[Test]` methods**.
- A local stable/canary coexistence smoke test.
- An exact-pixel visual comparator plus several manual capture/scoring tools.
- Windows, Android, macOS, and iOS CI build/publish jobs.
- Windows portable release packaging and desktop persistence/security implementations.

What does not exist at this snapshot:

- The proposed `MostaqlK.Engine`, `MostaqlK.Admin`, `MostaqlK.Desktop`, and `MostaqlK.Web.sln` architecture.
- Any `.razor`, Blazor, ASP.NET Core host, DuckDB, EF Core, Identity, DataProtection, Hangfire, FusionCache, SignalR, Parquet export, health endpoint, or `$PORT` listener.
- A Dockerfile, `.dockerignore`, Compose file, Railway/Render configuration, container CI job, or Linux application target.
- Conventional unit/integration projects referencing the production application assembly, coverage collection, browser E2E, deterministic visual baselines in CI, or production-like persistent-volume/restart tests.
- Release gating on the quality job, test-result/coverage artifacts, required-artifact enforcement, dependency auditing, SBOM, signing/checksums, or provenance.
- Locally verifiable evidence of Railway access, residential-site connectivity, live authentication, production Sentry delivery, production volume behavior, or production memory limits.

**Bottom line:** the snapshot is a Windows-first MAUI product with several credible bespoke checks. It is not yet a Linux/container/Railway-ready Blazor service, and the requested unit/integration/UI/E2E/visual/persistence definition of done is only partially represented.

## Current architecture and supported runtime surface

### Shipped source

`MostaqlK.csproj` is a single MAUI application project. There is no `.sln`/`.slnx`, `global.json`, `Directory.Build.*`, plain `net10.0` application/library target, or web host.

Declared target frameworks:

```text
net10.0-android
net10.0-ios
net10.0-maccatalyst
net10.0-windows10.0.19041.0   (Windows only)
```

Tool projects use plain `net10.0`, but that does not make the application Linux-compatible. `scripts/build-linux.ps1` explicitly says MAUI has no official Linux support and merely invokes a generic build.

Version metadata at the snapshot:

- `Version`: `1.0.4`
- `ApplicationDisplayVersion`: `1.0.4.dev85`
- `InformationalVersion`: `1.0.4.dev85`
- `ApplicationVersion`: `90`
- `FileVersion` / `AssemblyVersion`: `1.0.4.43`

The version contract test checks display/informational equality, base-version shape, positive build number, `.devN` form, and the maximum changelog dev tag. It does not require the assembly/file build component to equal `ApplicationVersion`.

### Current dependency/runtime surface

Principal application packages include:

- `CommunityToolkit.Mvvm` 8.4.2
- `Dapper` 2.1.89
- `HtmlAgilityPack` 1.12.4
- `Microsoft.Data.Sqlite` 10.0.10
- `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5
- `Sentry.Maui` 6.9.0
- MAUI Controls
- `System.Security.Cryptography.ProtectedData` 10.0.0

No current package references were found for Blazor, ASP.NET Core Identity, EF Core, ASP.NET Core DataProtection, DuckDB, Parquet, Hangfire, FusionCache, MudBlazor, Blazicons, Blazor-ApexCharts, SignalR, Testcontainers, WebApplicationFactory, bUnit, approval tests, or coverage.

The headless parser project uses `HtmlAgilityPack` **1.11.65**, while the app uses **1.12.4**. Because the test project links production source rather than referencing the app assembly, parser behavior can be tested against a different HTML dependency version.

### Requested target versus implementation

The untracked refactoring plan and tech-stack documents request:

- `MostaqlK.Engine`: pure `net10.0`, no MAUI.
- `MostaqlK.Desktop`: MAUI host using Engine.
- `MostaqlK.Admin`: .NET 10 Blazor Interactive Server.
- `MostaqlK.Web.sln`: Linux/cloud solution containing Engine and Admin only.
- ASP.NET Core Identity, EF Core SQLite for identity/admin data, Dapper for operational SQL, DuckDB, Parquet/ZSTD, Hangfire with separate SQLite storage, FusionCache, SignalR, Minimal API exports, persistent `/data`, `/data/keys`, `/health`, dynamic `$PORT`, and single-re scraper deployment.

None of that target surface is present in tracked source. The current `base/` steering also describes the older single-project desktop architecture; the untracked target documents are the source of the requested future design. That authority difference must be resolved by the parent before implementation.

## Quality gates: what actually runs and what it proves

### CI trigger and gate map

The only workflow is `.github/workflows/build-and-release.yml`.

Triggers:

- push to `main`
- push to `canary`
- pull request targeting `main`
- manual dispatch

Workflow-wide permission is `contents: write`, including the read-only quality job.

The `quality` job runs on `ubuntu-latest`, installs .NET `10.0.x`, and executes only:

1. `dotnet run --project tools/ParserTests -c Debug --no-launch-profile`
2. `dotnet run --project tools/CrashPathTests -c Debug --no-launch-profile`

It does **not** run:

- `DbMigrationTests`
- `ErrorHandlingAudit`
- `MostaqlK.UITests`
- coexistence smoke
- visual parity
- stress/live probes
- Linux/container/web builds
- web or browser tests
- coverage
- dependency vulnerability checks

Comments in the workflow say format is excluded because MAUI workload evaluation is needed, coexistence smoke is local-only, and adding `needs: quality` to release jobs is an owner decision. Release jobs currently do not depend on quality.

### Local quality gate

`tools/quality-gate.ps1` defaults to:

- ParserTests
- CrashPathTests
- `dotnet format MostaqlK.csproj --verify-no-changes --severity warn`

Optional switches add:

- Windows stable/canary Debug builds
- Android Debug build
- coexistence smoke

It does not invoke migration tests, the Roslyn audit, UI tests, visual tools, stress tests, Docker, or web tests.

The script's comment says the parser suite has 457 checks. That count was not independently executed or verified in this audit.

Git hooks are opt-in:

- `.githooks/pre-commit` calls the quality gate with `-Quick`.
- `.githooks/pre-push` calls the full quality gate.

They only run if the clone has `core.hooksPath=.githooks`. Hook activation and GitHub branch-protection settings are external/unverified.

### Gate inventory

| Mechanism | Classification | Actually verifies | Failure behavior | Enforcement |
|---|---|---|---|---|
| `tools/ParserTests` | Real executable custom regression/static harness | Parsing and formatting, source registry/descriptors, settings routing, feed state, notifications, assets, version/brand contracts, schema/domain and selected source contracts | Returns 1 when checks fail; live modes dispatch before offline suite | CI quality job; local gate/hooks |
| `tools/CrashPathTests` | Real executable custom harness | Retention, purge concurrency, background frame/tick policies, watchdog policy, portable extraction policy, reporting budgets, native crash-intake policy, digest/finalizer/storm hysteresis | Returns 1 on failed checks | CI quality job; local gate/hooks |
| `dotnet format` | Static formatting gate | Whitespace/style/analyzer formatting for the MAUI project at warn severity | `--verify-no-changes` returns nonzero on drift | Local gate/hooks; not CI |
| `tools/DbMigrationTests` | Real synthetic integration harness, not wired | v1→v5 migration, fresh schema, idempotency, source identity/unique keys, FTS row preservation, executor/client metadata | Synthetic checks fail nonzero; real-data mode merely prints version and returns success | Not CI or quality gate |
| `tools/ErrorHandlingAudit` | Informational Roslyn source audit | Four syntax-tree rules for error construction, swallowed catches, unread error messages, and missing tags | **Always returns 0**, even with findings | Not CI or quality gate |
| `tools/StressTest` | Manual live diagnostic/probe | Fixture parsing or paced anonymous live requests, inference distribution, failures/anomalies | Returns 3 only if every live listing is blocked; otherwise returns 0 even with failures/anomalies | Not a regression gate |
| `MostaqlK.UITests` | Real NUnit/Appium Windows UI suite | 43 launch/navigation/settings/details/feed/data-sync/debugger checks | Standard test-runner result, but non-hermetic setup and real-data dependencies | Not CI; project `TestWin` target invokes it |
| `tools/coexistence-smoke.ps1` | Real local integration smoke | Stable/canary process identity, mutexes, channel roots, preferences isolation, logs/dumps, second liveness pass | Collects failures and exits nonzero | Local-only; optional quality-gate switch; touches real channel roots |
| `tools/palette_diff.py` | Real exact-pixel visual comparator | Masked pixel differences between pre-captured state PNGs, missing states, size mismatch | Returns 1 on failures | Manual; captures are produced elsewhere; not CI |
| `tools/run_visual_parity_tests.py` | Manual Android capture/scoring runner | Launches nine hardcoded emulator states, captures and scores images | Missing baseline returns early; similarity return code is not checked; no mismatch threshold | Not a failing gate; not CI |
| `tools/image_similarity.py` | Manual comparator library/CLI | Pixel/MSE, SSIM, histograms, perceptual hashes, ORB, regional/palette scores | Nonzero only for input/comparison exceptions, not low similarity | Used by manual visual tools |
| Other capture/compare scripts | Manual diagnostics | Windows/mockup screenshots, crops, canvas normalization, per-band diffs | Generally report scores without pass/fail thresholds | Not CI |
| `find_pressable.py`, `find_unicode_icons.py`, `fix_missing_tajawal_fonts.py` | Informational or mutating maintenance | Source scans or XAML maintenance | Findings do not reliably fail; fixer can mutate XAML | Not quality gates |
| Reset/full-dump/temp click tools | Manual, side-effectful utilities | Real preferences/database mutation, WER configuration, physical mouse/cursor interaction | Not designed as tests | Must not run on a normal user profile or CI agent |

No dedicated placeholder test project was found. The nearest placeholder-like elements are the unsupported generic Linux build script, the non-asserting real-data migration mode, the always-zero error audit, visual runners that cannot fail on mismatch, and an Advanced Search UI test that proves only “no crash” for an unimplemented feature.

## Executable harness detail

### `tools/ParserTests`

This is a substantial real executable, not a placeholder. Its project links selected production `.cs` files into a headless `net10.0` executable and copies fixture files to output.

Offline coverage includes:

- Mostaql current/renamed/adversarial/listing markup.
- Arabic normalization, names, proposals, relative time, truncation, telemetry formatting.
- Degenerate inputs and synthetic cookie parsing.
- Nafezly descriptor/listing/detail/nullable-field/degenerate/contributor/executor cases.
- Typed facet/query round trips.
- `SourceFeedStore` coalescing, generation cancellation, row state, warm-peer prefetch, optimistic overlays.
- Layer resolver and channel identity.
- Settings catalog, validation, scope routing/harvest, cadence, mute/enablement.
- Toast branding/assets/grouping.
- PNG encoding/decoding and badge composition.
- Version/source-ID/color/theme/ticker/animation/diagnostic/Sentry static contracts.

It has anti-vacuity checks such as minimum scanned-file/call-site/catch counts, which is stronger than many source-lint scripts.

Important limitations:

- Source-linking avoids a MAUI project reference but does not exercise the app's conditional compilation, packaging, runtime services, or actual referenced dependency versions.
- Regex/text scans are not semantic compiler analysis.
- The fake feed provider verifies routing and call limits but does not model real server-side filtering.
- `BrandIconContract` uses a fixed two-module array rather than dynamically enumerating the source registry.
- It does not measure code coverage.
- Live modes bypass the offline suite rather than supplementing it.
- `RunAuditLive` has no visible pacing/backoff and returns nonzero on recorded issues.
- `RunLive` returns zero even when attachment downloads report `AUTHFAIL` or `ERROR`, and writes under its output directory despite a comment referring to `scratch/attachments`.
- Live output can contain project/owner data and attachment URLs. Cookie values are not intentionally printed, but live modes remain unsuitable for this read-only audit or ordinary CI.

### `tools/CrashPathTests`

This is a real executable with custom checks and temp filesystem activity. It validates policy algorithms and filesystem retention, including 2,000 parallel purge operations and simulated long-idle/background behavior.

It does **not** prove:

- Actual Windows native minidump capture.
- Watchdog process relaunch in a real crash.
- WER dump behavior.
- Sentry transport/delivery.
- Linux crash handling.
- Production process cleanup.

### `tools/DbMigrationTests`

This is a real synthetic SQLite integration harness using the production connection factory. It upgrades a historical v1 database to schema v5 and verifies preserved identities, constraints, idempotency, fresh-install schema, FTS rows, executor/client metadata, and cross-source identity rules.

Limitations:

- Repository columns are mirrored in raw SQL rather than exhaustively exercising every Dapper repository operation.
- `AppPathsShim.AppPaths.DatabasePath` is `string.Empty`, so real path resolution is not tested.
- WAL concurrency, busy handling, cross-process writers, restart durability, settings files, encrypted secrets, backups, volumes, and container filesystems are not covered.
- The one-argument “real database copy” mode executes `PRAGMA user_version`, prints it, and returns success without asserting version, schema, rows, or that the input was copied. It is not a real-data validation suite and must not be pointed at a user database during this audit.
- It is not in CI or the local quality gate.

### `tools/ErrorHandlingAudit`

The audit uses Roslyn syntax trees over `.cs` files and can emit a Markdown report. It does not compile or load an MSBuild workspace.

Its final `return 0` makes it informational regardless of violations. It needs either a caller that parses/enforces findings or a changed exit policy before it can be considered a gate. That policy choice belongs to the parent.

### `tools/StressTest`

Despite its name, this is not a memory/concurrency/soak suite. Default mode parses Nafezly fixtures. Live mode performs paced anonymous HTTP requests, honors `429`/`Retry-After`, and records tier/inference/failure/anomaly statistics.

The source documents that live mode should run from a residential network because datacenter IPs can receive Cloudflare challenges. Except for “all listings blocked,” failures/anomalies do not produce a failing exit code.

### `tools/ToastLab`

This is a manual MAUI UI lab project, not an automated test project. It is useful for visual/interactive development, not definition-of-done evidence.

## Windows UI suite

### Inventory and strength

`MostaqlK.UITests` is a real NUnit 4/Appium suite, not a placeholder.

Confirmed count: **43 `[Test]` methods in ten fixtures**:

| Fixture | Tests | Principal coverage |
|---|---:|---|
| `AppLaunchTests` | 1 | Launch/onboarding/session startup |
| `AboutPageTests` | 2 | External-link responsiveness, scrolling |
| `DataSyncTests` | 5 | UI search/counts against real SQLite FTS/aggregates |
| `ProjectsPageTests` | 6 | Search, pause/resume, refresh, feed scrolling, details navigation, execution label |
| `ProjectDetailsPageTests` | 3 | Back navigation, attachment command, scrolling |
| `UiDebuggerTests` | 2 | Diagnostic helper behavior |
| `SidebarPersistenceTests` | 1 | Statistic retained across pages |
| `SettingsPageTests` | 5 | Poll/rate/grouping/theme across page reloads; invalid-input flow |
| `SidebarNavigationTests` | 15 | Page/flyout/navigation stability |
| `FeedBackNavigationRegressionTests` | 3 | Back-navigation card retention, source morph, scroll survival |

The suite links a few production platform files but does not reference the app project. It tests the installed executable through Windows Automation, which is valid black-box UI coverage.

### Material risks and limitations

- **Not hermetic:** `AppiumSetup` launches a hardcoded Debug stable layout from `bin\Debug\net10.0-windows10.0.19041.0\win-x64\MostaqlK.exe`; there is no temporary Windows profile, isolated app-data root, seeded deterministic database, or network stub.
- **Interactive Windows dependency:** WinAppDriver is started from hardcoded Program Files paths and accessed at `127.0.0.1:4723`. The suite requires a Windows desktop session and is not suitable for the current Linux quality job.
- **Process collateral damage:** teardown enumerates processes named `MostaqlK` and force-kills survivors, potentially affecting unrelated stable/canary/user instances.
- **Real user data:** `DataSyncTests` reads `AppPaths.DatabasePath`, compares UI state with live FTS/aggregate results, and prints matched project IDs/titles into test output. That violates the audit's privacy constraint if run against a normal profile and creates a CI artifact privacy risk.
- **Viewport assumptions:** some tests compare realized native `ListViewItem` counts with the entire FTS match count. Native virtualization and data volume can make this brittle.
- **Data-dependent skips:** attachment and card tests may ignore/skip when expected user data is absent.
- **Fixed sleeps:** navigation and WinUI popup races are handled with sleeps/direct keyboard input, reducing determinism.
- **Settings mutations:** tests change real settings and do not universally restore original values. Persistence is tested across page reload, not process restart.
- **Misleading test name:** `Type_InvalidPollInterval_ShowsValidationMessage` only checks that Save remains present and then restores `60`; it does not assert a validation message.
- **Unimplemented-feature coverage:** Advanced Search's test asserts no crash only.
- **Weak side-effect assertions:** attachment resolve checks that a command was entered, not that resolution/download succeeded; About checks responsiveness, not that a browser opened.
- **Diagnostic privacy:** `UiDebugger` writes the entire UIA `PageSource` to NUnit output and timestamped XML files. These dumps can contain user-visible data and need retention/redaction policy.
- **No visual assertions:** no screenshots or image comparisons are part of the NUnit suite.
- **No accessibility, browser, performance, or clean-profile suite** was found.

## Visual tooling

### Real comparator

`tools/palette_diff.py` compares baseline/current `app.png` captures exactly by default and returns 1 on missing/mismatched states. `tools/palette-masks.json` masks transient clock text, DWM corners, focus visuals, and the animated today-count band.

This is useful infrastructure, but:

- It depends on captures made elsewhere.
- `--intersect` can hide missing states by comparing only shared states.
- Masking and baseline approval are manual.
- Capture viewport/DPI/locale/theme/animation determinism is not enforced.
- It is not in CI and has no baseline-approval workflow.

### Manual scoring/capture tools

- `run_visual_parity_tests.py`: hardcoded emulator `emulator-5554`, package/activity, nine states, 14-second wait, and crop `(0, 64, width, 2270)`. It does not fail on low similarity and is not resolution-adaptive.
- `image_similarity.py`: broad metric support but no pass/fail similarity threshold.
- `compare_images.py`, `parity_check.py`, `parity_cut.py`, `capture_page.py`, `band_report.py`, `region_cropper.py`: manual Windows capture/diff utilities. Some assume a hardcoded Debug stable executable and real app data. `parity_check.py` can force-kill all `MostaqlK.exe` processes during cleanup.
- `design_screenshot.py`, `capture_designs.py`: Python Playwright capture of **HTML design mockups**, not the application. They are not browser E2E.
- `snip_tool.py`: Windows screenshot GUI/CLI utility, not test infrastructure.

`tools/requirements.txt` is unpinned and does not list Playwright even though `design_screenshot.py` imports it. No lockfile or reproducible Python environment definition was found. The target repository has no JavaScript package toolchain, so any future browser stack must be .NET-native or an explicitly managed Python test environment rather than an assumed npm/bun app workflow.

## CI, build, release, and artifact map

### Jobs

| Job | Runner | Work performed | Material limitation |
|---|---|---|---|
| `quality` | Ubuntu | ParserTests + CrashPathTests | Only two harnesses; no MAUI build, migration, UI, visual, web, Docker, coverage, or security scan |
| Windows | Windows | MAUI workload install; `scripts/build.ps1`; `scripts/github-release.ps1`; artifact upload; conditional GitHub release | Stable/canary selected by branch; no UI tests or quality dependency |
| Android | Ubuntu | MAUI Android workload; build/deploy; artifact upload | Canary skipped; no emulator/E2E |
| macOS | macOS | MAUI Mac workload; build/deploy; artifact upload | Canary skipped; no UI/E2E |
| iOS | macOS | MAUI iOS workload; build/deploy; artifact upload | Canary skipped; no simulator/device tests |

Artifact uploads use `if-no-files-found: ignore`. A green job therefore does not prove that an expected executable/package exists.

There is no Linux/container job, Blazor build, DuckDB native-runtime check, Playwright application E2E, web integration test, visual-regression job, Railway deployment, or persistent-volume test.

### Release behavior

`scripts/github-release.ps1` creates:

- Stable tag: `v<baseVersion>` (currently the reusable `v1.0.4` form).
- Canary tag: `v<displayVersion>-canary`.
- Canary is marked prerelease.
- Existing releases are skipped unless forced.

The stable tag is not unique per dev/build. Later stable dev builds under the same base version can be skipped once `v1.0.4` exists unless the base version changes or force is used.

The script stages a Windows portable single-file executable and ZIP. No signing, checksum manifest, SBOM, provenance, or attestation was found. If `gh` is absent, the script proceeds as though a release is needed; downstream workflow behavior must be verified in a real runner.

`release-windows.ps1` can force-stop all `MostaqlK` processes and runs stable reset scripts by default except database reset unless requested. It publishes self-contained/ReadyToRun Arabic-satellite output and validates a WinUI MUI file. `release-macos.ps1` and `release-mobile.ps1` also invoke reset scripts and suppress reset failures. In `release-mobile.ps1 -Platform Both`, failure of one platform does not exit; if the other succeeds, the script can report completion successfully.

`scripts/test.ps1` references `scripts/test-parser.ps1`, but that file was not found; the actual wrapper is `tools/test-parser.ps1`. This is a likely broken local test entry point.

`scripts/quality.ps1` runs dependency/format/markdown checks rather than tests. It depends on external `dotnet-outdated` and invokes `bunx`, which conflicts with the target repository's explicit no-JavaScript-toolchain rule.

`scripts/zip-project.ps1` always includes the entire `.git` directory and includes tracked plus untracked non-ignored files. It is not safe release/support packaging without review, because history and unignored sensitive material could be included.

### Missing release/supply-chain controls

No repository infrastructure was found for:

- NuGet dependency vulnerability auditing.
- Locked transitive dependency resolution.
- SBOM generation.
- Checksums.
- Authenticode/store signing in CI.
- Provenance or artifact attestations.
- Test result (`.trx`) or coverage artifacts.
- Required-artifact enforcement.
- Action pinning to full commit SHAs.
- Reproducible SDK pinning (`global.json` is absent).
- Container image digest pinning.

CI uses .NET `10.0.x`, so SDK patch selection is time-dependent. Python dependencies are unpinned. Proposed Docker image tags in requirements are not digest-pinned.

## Persistence, paths, settings, SQLite, and secrets

### Current app-data model

`Core/Platform/ChannelIdentity.cs` is the only source of stable/canary identity. Desktop roots are:

- Stable: `%LocalAppData%\MostaqlK\`
- Canary: `%LocalAppData%\MostaqlK.Canary\`

`AppPaths` defines:

- Shared desktop `Data/` and `Settings/` beneath the channel root.
- `Settings/preferences.dat`.
- `Data/mostaqlk.db`.
- Per-version diagnostic directory `<channel-root>/<VersionTag>/`.
- Daily logs under `<VersionDirectory>/log/yyyy-MM-dd`.

Shared data/settings survive version changes. Seven-day log retention prunes the current build's logs and sibling version logs, not shared data. Migration copies missing root data/settings from the newest older version folder when root data is absent. Initialization is best-effort and swallows failures.

Linux path branches exist in `AppPaths`, but there is no Linux application target and no cloud host using them.

### Settings persistence

Settings use `preferences.dat` JSON containers through `FilePreferences`, `ISettingsRepository`, `ScopedSettings`, and `DeferredPreferences`. The flat container is system/global; per-source containers use source IDs.

Material persistence risks:

- Corrupt/unreadable preferences are silently replaced by an empty in-memory store.
- Writes use a fixed `.tmp` file followed by replace; if replace fails, the code falls back to direct overwrite.
- Outer write failures are swallowed.
- No cross-process file coordination, reload, fsync/durability guarantee, or write-failure result is visible.
- Deferred writes coalesce per key and flush at teardown, but `FlushAsync` reports through `FaultSink` and never rethrows.

Missing tests: process restart, concurrent writers, crash between temp/target writes, corrupt JSON, read-only/full disk, write failure reporting, deferred-write teardown, channel isolation, per-source migration, and backup/restore.

### SQLite

`SqliteConnectionFactory` has `CurrentSchemaVersion = 5` and applies:

```text
PRAGMA journal_mode = WAL;
PRAGMA busy_timeout = 5000;
```

It opens a connection per call, rejects newer schema versions, initializes fresh databases at v5, upgrades v1→v5 transactionally, backfills missing FTS rows, and ensures `app_secrets` exists without bumping `user_version`. FTS5 uses `unicode61 remove_diacritics 2`.

Visible gaps:

- No explicit `PRAGMA foreign_keys`.
- No explicit checkpoint/cache/synchronous policy.
- Schema verification is protected by a process-local lock, not cross-process coordination.
- WAL is configured but not tested under concurrent writers, restart, abrupt kill, disk-full, volume, or container conditions.
- Settings and secrets are outside migration-test coverage.
- `Infrastructure/Database/Migrations/README.md` documents versions 1–4 and omits the v5 migration despite code/file presence.

### Encrypted secrets and cookies

Current secret flow:

- `app_secrets(key, value, updated_at)` stores ciphertext in `mostaqlk.db`.
- `SecretRepository` encrypts/decrypts through `SecretProtector`.
- `CookieStoreProvider` initializes one store per source.
- `CookieStore` installs decrypted headers only into that source's cookie jar and persists only encrypted values.

Windows uses DPAPI `CurrentUser` with channel-specific entropy. This binds ciphertext to the Windows user; it is not directly portable to Linux/cloud. `SecretProtector.Windows.cs` declares `IsHardwareBacked => true`, but DPAPI CurrentUser alone does not establish hardware-backed key storage.

The mobile implementation uses AES-GCM, but derives its key from `Environment.MachineName`, `Environment.UserName`, and static strings via HKDF. The comments imply a keystore, while the file contains no Android Keystore, iOS Keychain, SecureStorage, or other OS-keystore call. This is a source-verifiable security/design mismatch requiring owner/security review, not an auditor-selected fix.

No tests were found for:

- Encrypt/decrypt round trip and restart.
- Wrong user/machine/channel behavior.
- Corrupt/foreign ciphertext.
- Key rotation or migration.
- Concurrent secret writes.
- Cookie persistence across process restart.
- Secret migration between desktop/mobile/cloud.

`MauiProgram` starts cookie loading with `_ = ...InitializeAllAsync()` rather than awaiting it. Whether this can race the first authenticated poll is unverified and needs a runtime startup-order test.

### Design-data seeding

`DesignDataSeeder` writes through real repositories, which is useful for fixtures, but both MVP and V3 paths call `ClearAllAsync` on the project store. It is not bound to a temporary database/profile. Running it against a normal installation can destroy real projects. The `App.xaml.cs` seed path does not check the returned `Result`. It must not be used as an unisolated test setup.

### Future web persistence requirements

The requested target adds Identity, DataProtection keys under `/data/keys`, EF Core admin/identity SQLite, operational Dapper SQLite, DuckDB/Parquet archive, and separate Hangfire SQLite storage. None exists.

The requirements' restart/volume acceptance criterion—container restart with `-v mostaqlk_data:/data` preserving projects, settings, and encrypted cookies—has no implementation or test yet. There is also contract drift: one cloud checklist mentions `settings.json`, while the shipped app uses `preferences.dat`; the parent must decide the target persistence contract.

## Deployment, Docker, Railway, Render, and health status

At the audited snapshot, repository search found no:

- `Dockerfile` or `*.containerfile`
- `.dockerignore`
- `docker-compose*.yml`/`.yaml`
- `railway.toml`/`railway.json`
- `render.yaml`/`render.yml`
- `Procfile`
- `fly.toml`
- Linux/cloud solution or web project
- `/health` endpoint
- `$PORT` binding
- `/data` volume configuration
- ASP.NET Core DataProtection key ring
- SignalR/Hangfire host
- generic-host graceful `SIGTERM` handling

These appear only in untracked requirements documents. There is no local evidence of Railway/Render account access, credentials, service settings, domains, TLS/proxy configuration, plans, replica count, persistent volumes, backups, restore behavior, or deployed logs. None should be inferred from the documents.

The requirements propose a multi-stage `mcr.microsoft.com/dotnet/sdk:10.0` / `aspnet:10.0` container, `$PORT`, `/health`, `/data`, single scraper replica, graceful `SIGTERM`, and 512 MB–1 GB validation. Those are target requirements, not current support.

## Telemetry, diagnostics, and privacy

Current telemetry:

- `Sentry.Maui` is configured with disk cache under `<AppPaths.CacheDirectory>/sentry`.
- Automatic session tracking is enabled.
- Release/environment and stacktrace/breadcrumb settings are present.
- A Sentry DSN is hardcoded in `MauiProgram.cs`; its value is intentionally omitted here.
- `CrashReporter` captures handled/unhandled/native-window events, writes logs/minidumps, sends Sentry events, flushes handled sends, and attaches crash logs to post-mortem events.

Current diagnostics:

- `InteractionLogger` writes MARK/ENTER/EXIT/FAULT/ERROR/NET records with an in-process lock.
- NET records require `MOSTAQLK_DIAG_NET=1`.
- `FeedTrace` is on by default in Debug and off by default in Release unless `MOSTAQLK_TRACE_FEED=1`; its intended payloads are IDs/indexes/counts/offsets rather than titles.
- `CrashReporter` writes full exception trees, `Exception.Data`, serialized context, and native minidumps.
- A fallback crash log uses the shared temp path and is not channel/version isolated.
- Age-based retention exists, but no visible size-based rotation or field-level redaction exists in interaction/crash serialization.

Privacy/security review is required for:

- Exception messages/context that may contain URLs or user content.
- Crash-log attachments sent to Sentry.
- UI test output containing project IDs/titles.
- Full UIA page-source dumps.
- Live parser/probe output and attachments.
- Sentry DSN ownership and environment management.
- Production session/cache recovery and delivery verification.

Actual Sentry delivery, session reporting, disk-cache recovery, sampling, privacy filters, and production behavior were not executed or externally verified.

## Definition-of-done gap matrix

| Required layer | Current evidence | Status | Exact missing evidence/infrastructure |
|---|---|---|---|
| Real unit/component tests | Broad custom parser/domain harness; source-linked rather than app assembly | **Partial** | Conventional production-reference unit project, framework choice, deterministic service/component tests, coverage and thresholds |
| Integration tests | Synthetic SQLite migration; Windows UI reads real DB | **Partial** | Repository/service integration against temp SQLite; settings/secrets; concurrency/WAL/restart; web auth/DataProtection/Identity; DuckDB/Parquet/Hangfire |
| Windows UI | 43 real Appium/NUnit tests | **Partial** | Isolated profile/DB/network, deterministic fixtures, process restart tests, safe teardown, privacy controls, CI-capable Windows session |
| Browser E2E | None for application; Playwright captures static mockups | **Absent** | Real web-app browser runner, seeded Identity user, server lifecycle, auth/navigation/CRUD/export/live-update flows, CI browser artifacts |
| Visual regression | Exact pixel comparator plus manual scoring | **Partial** | Deterministic capture pipeline, fixed viewport/DPI/locale/theme/animation, approved baselines/masks/thresholds, CI failure behavior and diff artifacts |
| Production-like persistence/restart/volume | None | **Absent** | Temp/container volume restart tests for SQLite/WAL, preferences, cookies, Identity, DataProtection keys, DuckDB/archive, Hangfire; backup/restore |
| Linux/container support | No Linux target or container | **Absent** | Engine/Admin web solution, multi-stage Dockerfile, `.dockerignore`, non-root runtime, healthcheck, dynamic port, SIGTERM, cgroup/disk validation |
| Railway/Render readiness | Requirements only | **Absent** | Service configuration, volume mount, secrets, `$PORT`, `/health`, single replica, proxy/header behavior, deployment smoke, staging evidence |
| Memory/performance/soak | Manual scraper probe, not resource stress | **Absent** | Bounded ingestion/export workloads, 25k/100k export cases, cgroup limits, RSS/CPU/disk/latency measurements, soak/restart/backpressure tests |
| Secret/DataProtection | Windows DPAPI/mobile AES implementation; no tests; web DataProtection absent | **Partial/security review** | Key lifecycle/rotation/backup, persistent key-ring tests, wrong-key behavior, cross-platform portability decision, mobile keystore review |
| Telemetry/observability | Sentry MAUI and desktop diagnostics configured | **Partial/unverified** | Delivery/cache/session tests, web structured logging/metrics/health, redaction/retention, alert verification |
| CI/release assurance | Two-harness quality job; independent release jobs | **Gap** | `needs: quality`, required artifacts, test/coverage reports, security scans, SBOM/checksums/signing/provenance decisions, reproducible SDK/deps |

## Exact additional infrastructure needed

The following are capabilities/artifacts needed to satisfy the requested definition of done. Where alternatives exist, they are options for the parent rather than an architectural decision by this auditor.

### 1. Production project/host boundary

Required capability:

- A pure `net10.0` engine/library with no MAUI dependency.
- A desktop host that consumes it.
- A Linux/cloud ASP.NET Core/Blazor host that consumes it without Desktop/Maui assets.
- A solution that builds the web slice without MAUI workloads.

The untracked requirements already name `MostaqlK.Engine`, `MostaqlK.Admin`, `MostaqlK.Desktop`, and `MostaqlK.Web.sln`. Implementing that exact layout is an owner decision, but some equivalent boundary is required before web/container tests can be real.

### 2. Conventional unit/component projects

Add one or more real test projects that reference the production engine/web assemblies, rather than linking selected source files.

- Unit tests for parsing/domain/settings/feed/crypto-independent policy and error mapping.
- Blazor component tests for rendering, validation, authorization state, loading/error/empty states.
- A framework choice (`xUnit`, NUnit, MSTest, or another approved runner) and coverage threshold must be selected by the parent.
- Existing custom harnesses can remain temporarily, but their dependency/conditional-compilation limitations should be recorded.

### 3. Integration test projects and fixtures

Add isolated integration coverage for:

- Every Dapper repository against a temporary SQLite file.
- WAL, busy timeout, concurrent writers, lock failures, abrupt restart, FTS consistency, schema upgrades, and newer-schema rejection.
- `preferences.dat` atomic writes, corruption, read-only/full disk, concurrent process writes, deferred flush, restart, channel/source scope.
- Secret round trips, corrupt/foreign ciphertext, wrong identity, restart, migration/rotation.
- ASP.NET Core Identity/EF migrations and admin authorization.
- DataProtection key creation, persistence under `/data/keys`, restart, wrong/missing key behavior, and key-ring backup/rotation.
- DuckDB Linux native loading, query/write behavior, concurrent access policy, Parquet/ZSTD round trip, corruption handling.
- Hangfire separate SQLite storage, enqueue/execute/retry/recovery.
- SignalR reconnect/live updates and Minimal API streaming export under slow/disconnected clients.

Fixtures must be synthetic and deterministic: stable IDs/timestamps, seeded databases, mock HTTP responses, synthetic cookies/keys, no user rows.

### 4. Browser E2E

Add a real application browser suite covering:

- Login/logout and authorization.
- Projects/list/detail navigation.
- Filters/search/pagination.
- Settings validation and persistence across restart.
- Admin operations and Identity behavior.
- Streaming export initiation/completion/cancellation.
- SignalR live update/reconnect.
- Health/error/empty states.

Runner options include a .NET browser driver or the already-used Python Playwright stack. The target has no JavaScript app toolchain, so the runner must be independently provisioned and pinned; it must not assume `package.json`, npm, or bun.

### 5. Deterministic visual regression

Extend the existing comparator rather than duplicating it:

- Fixed browser/emulator/desktop viewport, DPR, scale, locale, fonts, theme, and data.
- Animation disable/freeze controls and approved transient masks.
- Baseline approval and versioning workflow.
- Explicit per-state thresholds and missing-state failure.
- Capture orchestration that returns nonzero on mismatch.
- CI upload of current/baseline/diff/heatmap artifacts with privacy review.

The current `palette_diff.py` can be a comparator, but it is not a complete capture/gating pipeline.

### 6. Isolated Windows UI execution

Before UI tests can be CI-safe:

- Use a temporary Windows profile/app-data root and temporary database.
- Seed deterministic project/settings data without `ClearAllAsync` on a real store.
- Stub/block external network or use a local HTTP fixture server.
- Parameterize executable path/build configuration/channel.
- Replace global process kills with PID-scoped cleanup.
- Restore settings and remove temporary data.
- Prevent project titles/IDs and full UIA dumps from entering ordinary logs/artifacts, or redact/encrypt them.
- Add process-restart persistence and actual validation-message assertions.

### 7. Container and deployment test project

Add:

- Multi-stage Dockerfile using the approved .NET 10 SDK/runtime images.
- `.dockerignore` excluding tests, secrets, user data, build outputs, and repository metadata as appropriate.
- Non-root runtime user and writable `/data`.
- `/health` and, if required, separate readiness/liveness behavior.
- `$PORT` binding and forwarded-header/proxy tests.
- Graceful `SIGTERM` test covering pipeline cancellation, queue drain, Hangfire/SQLite flush, and bounded shutdown.
- Container build/smoke tests on Linux.
- Restart tests reusing the same named volume.
- DataProtection key persistence tests on the same volume.
- Disk-full/read-only-volume and corrupted-state tests.
- DuckDB native-runtime validation inside the actual image.

A container test can use Docker directly in CI or a Testcontainers-style harness; the parent should choose.

### 8. Railway/Render staging configuration

Required service-level inputs:

- Account/project/service access and deployment credentials.
- A persistent `/data` volume with documented backup/restore.
- Secrets for cookies, Identity/admin credentials, DataProtection custody, Sentry configuration, and any external API keys.
- `$PORT` and `/health` configuration.
- Single scraper replica or an explicitly designed multi-replica coordination strategy.
- Resource limits and autoscaling/restart policy.
- Domain/TLS/reverse-proxy behavior and forwarded headers.
- Deployment smoke and post-deploy persistence checks.

No deployment should be inferred or attempted from source alone.

### 9. Performance/memory/soak suite

Add measurable tests for:

- The requirements' 25k and 100k export workloads.
- Large ingestion batches and backpressure.
- 512 MB and 1 GB cgroup limits.
- RSS/CPU/disk/latency thresholds.
- Slow clients and disconnected streams.
- Soak with repeated polling/export/restarts.
- DuckDB memory settings and Parquet compression behavior.
- Graceful shutdown under load.

The existing `StressTest` does not cover these resource behaviors.

### 10. CI enforcement and artifacts

At minimum:

- Make release/publish jobs depend on an expanded quality job (`needs: quality` or equivalent).
- Run migration tests and make the error audit enforceable.
- Add Linux web build/tests, container tests, browser E2E, visual tests, and isolated Windows UI jobs.
- Use `if-no-files-found: error` for required artifacts.
- Publish `.trx`, coverage, visual diffs, container logs, and test summaries with retention/privacy controls.
- Reduce workflow permissions to least privilege; `contents: write` is not needed for a read-only quality job.
- Pin SDK, dependencies, actions, and images to approved versions/digests.
- Add NuGet vulnerability audit and an SBOM.
- Decide signing, checksums, provenance, and attestation requirements.
- Repair `scripts/test.ps1` and the mobile `Both` failure masking before relying on those entry points.
- Decide stable release-tag uniqueness so repeated stable dev releases are not silently skipped.

### 11. Observability and privacy controls

Add or verify:

- Structured web logs with correlation IDs and redaction.
- Metrics for memory/cgroup pressure, disk, SQLite locks, queue depth, pipeline lag, scraper failures, export duration, and Sentry delivery health.
- Health/readiness semantics that do not expose secrets or user data.
- Sentry environment/DSN management, sampling, retention, and privacy filters.
- Redaction for exception messages/context, logs, UI dumps, test output, screenshots, and live probe output.
- Size-based log rotation and artifact retention.
- Actual telemetry delivery/cache-recovery/session tests.

## Local prerequisites versus external facts

### Local prerequisites implied by current tools

- Windows desktop session for Appium/WinAppDriver and Windows capture tools.
- .NET 10 SDK and appropriate MAUI workloads for desktop/mobile builds.
- Android SDK/emulator/adb and Java for Android/visual scripts; the quality gate contains a hardcoded JDK path.
- A prebuilt Debug stable Windows executable for UI/parity tools.
- Python packages from `tools/requirements.txt`, plus Playwright/Chromium for mockup capture; versions are not locked.
- A local static server for design captures.
- `gh` for GitHub release operations.
- Explicitly supplied cookies and residential connectivity for live Mostaql/Nafezly probes.
- Owner-controlled Git hook activation.

These prerequisites were inferred from source; none was installed or validated in this audit.

### External facts that remain unverified

- Railway/Render access, credentials, plans, service configuration, volumes, backups, domains, TLS/proxy behavior, replica settings, and production logs.
- GitHub branch protection, required checks, runner availability, existing releases/artifacts, and local hook activation.
- Residential Mostaql/Nafezly connectivity, Cloudflare behavior, live markup, authentication, rate limits, and attachment downloads.
- Production Sentry ownership, delivery, session tracking, cache recovery, sampling, and privacy behavior.
- Production memory/cgroup limits, disk quotas, restart persistence, and backup/restore behavior.
- Signing certificates, app-store provisioning, release credentials, and actual package validity.
- Runtime success of any build/test/container/deploy command, because none was executed.

## Risks and documentation drift

### High-priority source-verifiable risks

1. **Target architecture is absent.** Requirements assume Blazor/cloud components that do not exist; claiming Railway readiness would be unsupported.
2. **Mobile secret-key claim/source mismatch.** Comments imply hardware-backed storage, while code derives AES key material from machine/user identifiers and static strings.
3. **Tests can touch user data and unrelated processes.** UI tests use the real channel database/settings, print row data, and globally kill `MostaqlK` processes. Coexistence smoke and design seeding also use real roots.
4. **Release is not quality-gated.** Release jobs do not need the quality job; required artifacts can be absent while upload steps succeed.
5. **Settings persistence can fail silently.** Corrupt input resets to empty; write/replace/fallback failures are swallowed; deferred flush does not rethrow.
6. **Web DataProtection/key custody is absent.** Windows DPAPI is not a cloud key ring; no persistent `/data/keys` implementation exists.
7. **Diagnostic/telemetry privacy is not proven.** Exception/context serialization, UIA dumps, UI test output, and Sentry crash attachments need redaction/retention review.

### Medium-priority risks and drift

- ParserTests links source and uses a different HtmlAgilityPack version from the app.
- ErrorHandlingAudit cannot fail; StressTest and visual scoring tools mostly cannot fail on their reported defects.
- Migration real-data mode is non-asserting; migration README omits v5.
- `scripts/test.ps1` likely points to a missing wrapper.
- Mobile `Both` release mode can mask one platform's failure.
- Stable release tags reuse the base version and can skip later dev releases.
- `zip-project.ps1` includes `.git` and untracked non-ignored files.
- Python dependencies are unpinned; Playwright is missing from `requirements.txt`.
- Proposed package versions use wildcards/preview versions; the DuckDB prose says 2.0 LTS while the named package is `2.0.1-preview.1`. Exact version/support status must be verified before implementation.
- Cloud requirements mention `settings.json`, while current settings are `preferences.dat`.
- CI grants `contents: write` globally and uses floating .NET/action/image versions.
- No SBOM, vulnerability audit, checksums, signing, provenance, or attestation was found.
- The fallback crash log is shared temp storage rather than channel/version isolated.

## Exact files read

The following files were read in full during discovery unless explicitly labeled “targeted.” Large files were read in contiguous chunks. Paths are relative to `D:\.Private\MostaqlK-Canary-Blazor` unless absolute.

### Mandatory, steering, product, and requirements documents

- `AGENTS.md`
- `MostaqlK.csproj`
- `.github/workflows/build-and-release.yml`
- `tools/quality-gate.ps1`
- `docs/requirements/mostaql-scraper/mostaqlk_blazor_admin_refactoring_plan.md`
- `docs/requirements/mostaql-scraper/mostaqlk_admin_tech_stack.md`
- `docs/requirements/mostaql-scraper/mostaqlk_scraper_consistency_hardening_playbook.md`
- `.repertoire/.steering/base/structure.md`
- `.repertoire/.steering/base/product/README.md`
- `.repertoire/.steering/base/tech/README.md`
- `.repertoire/.steering/v1/product/README.md`
- `.repertoire/.steering/v1/tech/README.md`
- `.repertoire/.steering/v1/product/configuration-reference.md`
- `.repertoire/.steering/v3/backend-ui-contract.md`
- `.repertoire/.steering/v3/animation-safety.md`
- `docs/UNITS.md`
- `README.md`
- `.editorconfig`
- `.gitignore`
- `.githooks/pre-commit`
- `.githooks/pre-push`
- `Infrastructure/Database/Migrations/README.md`
- `tools/ParserTests/README.md`
- `tools/ParserTests/Fixtures/nafezly/capture-manifest.md`
- `tools/ParserTests/Fixtures/nafezly/detail-extra.meta.json`
- `tools/ParserTests/Fixtures/nafezly/detail-in-progress.meta.json`
- `tools/ParserTests/Fixtures/nafezly/detail-open.meta.json`
- `tools/ParserTests/Fixtures/nafezly/listing-filtered.meta.json`
- `tools/ParserTests/Fixtures/nafezly/listing-page1.meta.json`
- `tools/ParserTests/Fixtures/nafezly/listing-page2.meta.json`
- `tools/ParserTests/Fixtures/nafezly/listing-page3-probe.meta.json`
- `CHANGELOG.md` — targeted version/heading searches, not claimed as a full read
- `App.xaml.cs` — targeted seed/argument searches, not claimed as a full read

Skill instructions read outside the repository as required by the task:

- `C:\Users\karim\.qoder\skills\document\SKILL.md`
- `C:\Users\karim\.qoder\skills\document\references\write.md`
- `C:\Users\karim\.qoder\skills\document\references\guidelines.md`

### Production persistence, security, startup, and diagnostics files

- `Core/Platform/AppPaths.cs`
- `Core/Platform/LogDirectoryPurger.cs`
- `Core/Platform/ChannelIdentity.cs`
- `Core/Platform/FilePreferences.cs`
- `Core/Platform/FilePreferencesSettingsRepository.cs`
- `Core/Platform/DeferredPreferences.cs`
- `Core/Sources/ISettingsRepository.cs`
- `Core/Sources/ScopedSettings.cs`
- `Infrastructure/Database/SqliteConnectionFactory.cs`
- `Infrastructure/Database/ISecretRepository.cs`
- `Infrastructure/Database/SecretRepository.cs`
- `Infrastructure/Database/DesignDataSeeder.cs`
- `Infrastructure/Security/SecretProtector.cs`
- `Infrastructure/Security/SecretProtector.Windows.cs`
- `Infrastructure/Security/_SecretProtector.Mobile.cs`
- `Services/CookieStoreProvider.cs`
- `Services/CookieStore.cs`
- `Services/Diagnostics/InteractionLogger.cs`
- `Services/Diagnostics/CrashReporter.cs`
- `Services/Diagnostics/FeedTrace.cs`
- `MauiProgram.cs`

### Headless tools and UI test project

- `tools/ParserTests/ParserTests.csproj`
- `tools/ParserTests/Program.cs`
- `tools/ParserTests/VersionContract.cs`
- `tools/ParserTests/BrandIconContract.cs`
- `tools/CrashPathTests/CrashPathTests.csproj`
- `tools/CrashPathTests/Program.cs`
- `tools/DbMigrationTests/DbMigrationTests.csproj`
- `tools/DbMigrationTests/Program.cs`
- `tools/DbMigrationTests/AppPathsShim.cs`
- `tools/ErrorHandlingAudit/ErrorHandlingAudit.csproj`
- `tools/ErrorHandlingAudit/Program.cs`
- `tools/StressTest/StressTest.csproj`
- `tools/StressTest/Program.cs`
- `tools/ToastLab/ToastLab.csproj` — inventoried
- `tools/test-parser.ps1`
- `tools/coexistence-smoke.ps1`
- `MostaqlK.UITests/MostaqlK.UITests.csproj`
- `MostaqlK.UITests/AppiumSetup.cs`
- `MostaqlK.UITests/AppLaunchTests.cs`
- `MostaqlK.UITests/DataSyncTests.cs`
- `MostaqlK.UITests/FeedBackNavigationRegressionTests.cs`
- `MostaqlK.UITests/ProjectDetailsPageTests.cs`
- `MostaqlK.UITests/ProjectsPageTests.cs`
- `MostaqlK.UITests/SettingsPageTests.cs`
- `MostaqlK.UITests/SidebarNavigationTests.cs`
- `MostaqlK.UITests/SidebarPersistenceTests.cs`
- `MostaqlK.UITests/UiDebuggerTests.cs`
- `MostaqlK.UITests/AboutPageTests.cs`
- `MostaqlK.UITests/Utils/UiDebugger.cs`

### Build/release/utility scripts

- `scripts/build-linux.ps1`
- `scripts/build-macos.ps1`
- `scripts/build-mobile.ps1`
- `scripts/build.ps1`
- `scripts/clean.ps1`
- `scripts/deploy.ps1`
- `scripts/github-release.ps1`
- `scripts/quality.ps1`
- `scripts/release-windows.ps1`
- `scripts/release-macos.ps1`
- `scripts/release-mobile.ps1`
- `scripts/run.ps1`
- `scripts/watch.ps1`
- `scripts/zip-project.ps1`
- `scripts/test.ps1`

### Visual, Python, and maintenance tools

- `tools/requirements.txt`
- `tools/palette_diff.py`
- `tools/palette-masks.json`
- `tools/run_visual_parity_tests.py`
- `tools/image_similarity.py`
- `tools/compare_images.py`
- `tools/parity_check.py`
- `tools/parity_cut.py`
- `tools/design_screenshot.py`
- `tools/capture_designs.py`
- `tools/capture_page.py`
- `tools/capture_mostaql_projects.py`
- `tools/band_report.py`
- `tools/region_cropper.py`
- `tools/snip_tool.py`
- `tools/db_audit.py`
- `tools/find_pressable.py`
- `tools/find_unicode_icons.py`
- `tools/fix_missing_tajawal_fonts.py`
- `tools/enable-full-dumps.ps1`
- `tools/temp/click_win.py`
- `tools/temp/cursor_probe.py`
- `tools/reset-close-behavior-preference.ps1`
- `tools/reset-local-database.ps1`
- `tools/reset-onboarding-preference.ps1`
- `tools/generate_onboarding_icons.py`
- `tools/generate_tray_icons.py`
- `tools/manage_icons.py`
- `tools/recolor-banner.py`

Raw Mostaql/Nafezly fixture HTML files were exercised by the parser program and metadata was read, but the raw HTML files were not individually claimed as full reads here. Historical scratch Python files under `.repertoire/progress/python/parser/scratch/` were discovered but are not treated as maintained suites.

## Raw Evidence

- **E01 — Runtime/project shape:** `MostaqlK.csproj:4-5` declares only MAUI platform targets; `MostaqlK.csproj:51-56` carries the current version metadata; `MostaqlK.csproj:130-146` and `:230-242` define `TestWin` and Windows publish targets. Glob found no web/Engine/Desktop solution or `.razor` files.
- **E02 — CI coverage:** `.github/workflows/build-and-release.yml:28-43` installs .NET and runs only ParserTests/CrashPathTests; `:45-102` defines quality and Windows jobs; `:104-183` defines mobile/macOS jobs. Artifact steps use `if-no-files-found: ignore`. Release jobs do not declare `needs: quality`.
- **E03 — Local gate:** `tools/quality-gate.ps1:62-98` runs parser/crash/format; `:101-125` adds optional builds/smoke. No invocation of migration, error audit, UI, visual, stress, Docker, or web tests appears.
- **E04 — Parser harness:** `tools/ParserTests/ParserTests.csproj:5` targets `net10.0`; `:14-20` links production source; `:22-155` lists linked files and `HtmlAgilityPack` 1.11.65. `Program.cs:45-55` dispatches live modes before offline checks; `:185-197` aggregates custom results; `:1029`, `:1043`, `:2713`, and `:2873` show anti-vacuity/source-contract checks.
- **E05 — Crash harness:** `tools/CrashPathTests/Program.cs` is a complete executable policy/filesystem harness and returns 1 on failures. It does not invoke actual native crash/WER/Sentry transports.
- **E06 — Migration harness:** `tools/DbMigrationTests/Program.cs` implements synthetic v1→v5/fresh-schema/FTS checks. `AppPathsShim.cs` sets `AppPaths.DatabasePath` to `string.Empty`. The one-argument real-data branch prints `user_version` and returns success without assertions.
- **E07 — Error audit:** `tools/ErrorHandlingAudit/Program.cs:73-89` parses C# with Roslyn and writes findings; the method ends with `return 0`.
- **E08 — Stress probe:** `tools/StressTest/Program.cs:11-12` documents fixture/live modes and residential-network guidance; `:141-146` prints failures/anomalies and returns 0 unless all listings are blocked.
- **E09 — UI suite:** `MostaqlK.UITests/MostaqlK.UITests.csproj:4-25` defines NUnit/Appium/SQLite packages. Targeted `[Test]` count is 43 across ten fixtures. `AppiumSetup.cs:28-82` launches a hardcoded Debug stable executable and WinAppDriver; `:150-173` globally terminates `MostaqlK` processes. `DataSyncTests.cs:22` uses the real DB; `:154` prints project ID/title; `SettingsPageTests.cs:173-190` does not assert a validation message; `Utils/UiDebugger.cs:24-45` writes full UIA page source.
- **E10 — Visual behavior:** `tools/palette_diff.py:53-62` compares pixels; `:106-126` handles missing/mismatched states; `:159` returns 1 on failures. `run_visual_parity_tests.py:46-90` uses hardcoded adb launch/crop; `:99-100` returns on missing baseline; `:115` invokes similarity without checking status. `image_similarity.py:700-705` exits nonzero only on exceptions. `design_screenshot.py:19-56` uses Playwright to capture served mockups.
- **E11 — Python environment:** `tools/requirements.txt:1-9` lists unpinned packages and omits Playwright. No package lock/environment definition was found.
- **E12 — App data/settings:** `Core/Platform/AppPaths.cs:110-206` derives version/data/settings/log paths; `:247-265` initializes directories; `:509-516` applies seven-day log pruning. `FilePreferences.cs:248-292` clears corrupt stores, writes a fixed temp file, falls back to direct overwrite, and swallows outer failures. `DeferredPreferences.cs:104-127` drains without rethrowing; `:176-178` reports through `FaultSink`.
- **E13 — SQLite:** `Infrastructure/Database/SqliteConnectionFactory.cs:18` sets schema v5; `:93` applies WAL and 5-second busy timeout; `:102-164` guards/executes schema migration; `:221` defines `app_secrets`. No explicit `foreign_keys`, checkpoint, synchronous, or cross-process lock setting was found.
- **E14 — Secret protection:** `Infrastructure/Security/SecretProtector.Windows.cs:10-19` uses DPAPI CurrentUser and declares hardware-backed. `_SecretProtector.Mobile.cs:21-56` uses AES-GCM with HKDF material from machine/user/static strings and contains no OS-keystore API.
- **E15 — Cookie startup:** `MauiProgram.cs:325` starts `InitializeAllAsync()` fire-and-forget. `MauiProgram.cs:63-80` configures Sentry, disk cache, and automatic sessions; the DSN value is redacted and must not be copied.
- **E16 — Diagnostics/privacy:** `Services/Diagnostics/InteractionLogger.cs:43-60` gates NET logs; `:182-201` serializes data and appends under an in-process lock. `CrashReporter.cs:551` attaches crash logs to Sentry; `:657` uses a shared temp fallback log. `FeedTrace.cs:32-50` is Debug-on/Release-off by default; `:69` limits intended payloads.
- **E17 — Destructive fixture setup:** `Infrastructure/Database/DesignDataSeeder.cs:206` and `:316` clear the project store before MVP/V3 seeding. `tools/coexistence-smoke.ps1:177-189` backs up/injects real channel preferences; `:189` launches real binaries; `:292-295` restores in `finally`.
- **E18 — Build/release scripts:** `scripts/build-linux.ps1:1-11` explicitly describes unsupported MAUI Linux and runs a generic build. `scripts/github-release.ps1:38-42` reuses stable base-version tags; `:62-75` skips existing releases unless forced. `scripts/release-mobile.ps1:40-55` does not fail `Both` when one platform fails. `scripts/test.ps1:3` references a missing `scripts/test-parser.ps1`. `scripts/zip-project.ps1:24-33` includes untracked files and `.git`.
- **E19 — Deployment absence:** Glob/Grep at the snapshot found no Dockerfile, `.dockerignore`, Compose, Railway/Render/Fly/Procfile configuration, health endpoint, DataProtection web configuration, DuckDB/Parquet/Hangfire implementation, or Linux web target. These occur only in untracked requirements.
- **E20 — Target acceptance criteria:** `docs/requirements/mostaql-scraper/mostaqlk_blazor_admin_refactoring_plan.md:332-337` requires Linux/Docker web build without MAUI workloads, desktop build/smoke/UI success, container `/health` 200, and named-volume restart preservation. None is implemented or executed.
- **E21 — Fixture provenance:** `tools/ParserTests/Fixtures/nafezly/capture-manifest.md` and the seven metadata files document capture time/method/status/hash and Cloudflare pacing/recovery. They support offline parser fixtures, not current live-site availability.
- **E22 — Snapshot/status:** read-only Git inspection confirmed commit `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1`. Untracked items observed were `.repertoire/agents/admin-mockup-analyst.md`, `.repertoire/agents/scraper-spec-analyst.md`, and `docs/requirements/`. Other agents' reports were not edited.

## Findings

1. **F01 — Critical target gap:** the requested Blazor/Engine/cloud architecture is absent. No honest Railway/Render readiness claim can be made from this snapshot.
2. **F02 — High:** release/publish jobs are independent of the quality job, and artifact uploads tolerate missing outputs. A green workflow does not prove quality or artifact existence.
3. **F03 — High:** the only CI quality checks are two custom harnesses. Migration, UI, visual, integration, browser, container, persistence, performance, and security validation are outside CI.
4. **F04 — High:** Windows UI tests are real but non-hermetic. They use real data/settings, print row identifiers/titles, can kill unrelated app processes, and cannot safely run as-is on a shared agent.
5. **F05 — High:** mobile secret protection comments imply hardware-backed storage, but the implementation derives key material from machine/user identifiers and static strings. Security review is required.
6. **F06 — High:** settings persistence can silently discard corrupt state or fail writes without surfacing failure. Restart/concurrency/disk-failure tests are missing.
7. **F07 — High:** web DataProtection, persistent key custody, volume restart, and cookie/settings preservation have no implementation or tests.
8. **F08 — High:** diagnostic and telemetry paths lack demonstrated redaction/retention controls; UIA dumps, UI output, crash attachments, and exception context can expose user data.
9. **F09 — Medium:** several tools are named like tests but cannot enforce their findings: ErrorHandlingAudit always returns 0; StressTest returns 0 with most failures; visual scoring tools do not fail on low similarity; migration real-data mode does not assert.
10. **F10 — Medium:** ParserTests is broad and valuable but source-links code and uses a different HtmlAgilityPack version, so it is not a substitute for production-assembly unit/integration tests or coverage.
11. **F11 — Medium:** design seeding clears the real project store, and coexistence smoke uses real channel roots. Neither is safe unisolated fixture setup.
12. **F12 — Medium:** cookie initialization is fire-and-forget at startup; authenticated-first-poll behavior is not guaranteed by source and needs runtime verification.
13. **F13 — Medium:** release tooling has correctness/safety gaps: stable tag reuse, mobile `Both` failure masking, likely broken `scripts/test.ps1`, and `.git` inclusion in `zip-project.ps1`.
14. **F14 — Medium:** dependency/runtime reproducibility is weak: no `global.json`, floating CI SDK/action/image versions, unpinned Python packages, wildcard/preview target versions, and no vulnerability audit/SBOM/provenance.
15. **F15 — Medium:** documentation/contract drift exists: migration README omits v5; cloud docs mention `settings.json` versus current `preferences.dat`; DuckDB “LTS” prose conflicts with a preview package name.
16. **F16 — Informational:** fixture provenance and Cloudflare pacing evidence are good, but they are historical offline evidence. Live residential connectivity/authentication remains external and unverified.
17. **F17 — Informational:** current Sentry configuration includes disk caching and automatic sessions, but production delivery, recovery, privacy, and alert behavior are unverified.

## Open Questions / Blockers

1. Which architecture is authoritative for implementation: current `base/` + shipped `v1/` MAUI, or the untracked Blazor/cloud refactoring requirements? The active `v3/` feature docs apply only to their covered features and do not themselves implement the web target.
2. Are Railway and Render both required, or alternatives? What accounts, plans, regions, volumes, backups, domains, and deployment credentials are available?
3. What exact DuckDB version is approved: the prose's “2.0 LTS” or the named `2.0.1-preview.1` package? What Linux architectures/native libraries must be supported?
4. What is the target settings contract: retain `preferences.dat`, migrate to EF/Identity-backed settings, or support both? How are existing cookies/settings migrated?
5. Who owns DataProtection key generation, persistence, rotation, backup, restore, and access policy? Is cross-platform ciphertext migration required?
6. What test framework, coverage thresholds, browser runner, and visual approval policy does the parent want?
7. May any test use live Mostaql/Nafezly access? If yes, who supplies credentials, residential egress, rate limits, and safe data handling?
8. What production memory/CPU/disk limits and export dataset sizes are binding? The requirements mention 512 MB–1 GB and 25k/100k exports but need confirmed acceptance thresholds.
9. What Sentry project/DSN ownership, sampling, retention, redaction, and alerting policy is approved?
10. What signing, store provisioning, SBOM, checksums, provenance, and release-tag policies are required?
11. Are Windows UI/browser/emulator jobs available in the intended CI environment, and what privacy controls are required for their artifacts?
12. What GitHub branch protection/required checks currently exist? This cannot be inferred locally.
13. Should stable releases use a unique tag per dev/build, or continue reusing the base-version tag with force/manual intervention?

## Suggested Next Actions for Parent

1. **Resolve authority and deployment choices first:** confirm the target project layout, Railway/Render choice, settings contract, DuckDB version, DataProtection custody, and release/version policy. Do not treat untracked requirements as implemented infrastructure.
2. **Create the minimum buildable web boundary:** pure Engine library, cloud/Admin host, desktop consumer, and a web-only solution that builds on Linux without MAUI workloads. Keep the existing desktop product buildable.
3. **Make existing checks enforceable:** add migration tests to the quality path; give ErrorHandlingAudit an enforced exit policy or wrapper; repair `scripts/test.ps1` and mobile `Both` failure masking; make release jobs depend on quality; use `if-no-files-found: error`.
4. **Isolate and privacy-harden test execution:** temporary Windows profiles/databases, synthetic seeds, PID-scoped cleanup, network stubs, settings restoration, and redaction/prevention of row data and UIA dumps in artifacts.
5. **Add the missing test layers:** production-reference unit/component tests, SQLite/settings/secrets integration tests, Blazor component tests, real browser E2E, deterministic visual regression, and performance/cgroup/soak tests.
6. **Add container and persistence validation:** Dockerfile/`.dockerignore`, dynamic `$PORT`, `/health`, non-root `/data`, `SIGTERM`, volume restart, DataProtection key persistence, DuckDB native loading, backup/restore, and disk-failure tests.
7. **Configure Railway/Render only after staging inputs exist:** service access, secrets, volume, single-replica policy, proxy/header behavior, resource limits, and telemetry. Validate in staging before any production deployment.
8. **Perform live-site verification separately and explicitly:** residential connectivity, authentication, Cloudflare/rate-limit behavior, markup drift, and attachment downloads, using approved credentials and pacing. Do not add live probes to ordinary CI by default.
9. **Harden supply chain and release controls:** pin SDK/dependencies/actions/images, add NuGet audit and SBOM, decide checksums/signing/provenance, fix stable tag reuse, and stop using `.git`-including project ZIPs for release packaging without review.
10. **Review security/privacy findings before release:** mobile key derivation versus keystore claims, Windows DPAPI portability/hardware-backed wording, fire-and-forget cookie initialization, silent settings failures, destructive seeding, Sentry DSN management, and diagnostic redaction.
11. **Run a later authorized validation pass:** execute the approved builds/tests/container/staging checks, capture `.trx`/coverage/visual/container evidence, and record external production facts separately. No such execution was performed in this audit.
