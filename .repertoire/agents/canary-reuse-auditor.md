# Canary Reuse Audit — MostaqlK.Engine / MostaqlK.Admin Proposal

**Role:** `canary-reuse-auditor`  
**Workspace:** `D:\.Private\MostaqlK-Canary-Blazor`  
**Audited commit:** `e5f71ae9877de4aa73b662d4c7f6ba4286b79ec1` (verified with read-only `git -C ... rev-parse HEAD`)  
**Audit type:** read-only architecture, reuse, coupling, invariant, and test-seam investigation  
**Current product scope:** V1 repository behavior plus the current V3 multi-source implementation present in this snapshot  
**Proposal under evaluation:** a pure `net10.0` `MostaqlK.Engine`, a Blazor Interactive Server `MostaqlK.Admin`, SQLite as the live store, DuckDB for analytics, Linux container deployment, byte-budgeted queues, and anti-starvation DWRR scheduling.

## 0. Scope, Method, and Limits

This audit establishes **what exists, what is reusable, what is coupled, and what the proposal assumes incorrectly**. It does not select the final architecture, project layout, cloud provider, authentication design, DuckDB ownership model, or DWRR algorithm.

No source/configuration was edited. No builds, tests, migrations, network calls, database reads/writes, package installs, or deployments were run. The only file written is this report. No cookie values, secrets, credentials, or user database rows were reproduced. Fixture/title data was not copied into this report.

No skill was invoked: this was explicitly a read-only Ask-mode audit, for which repository instructions waive mandatory skill usage.

### Executive conclusion

The proposal is **not a greenfield extraction**. The snapshot already contains a substantial platform-neutral, multi-source engine embedded in one MAUI executable. The strongest reusable assets are:

- domain/source identity models and source contracts;
- Mostaql and Nafezly descriptors, discovery/enrichment implementations, and parser stacks;
- shared parsing engines;
- per-source pipeline composition, diffing, in-flight tracking, token-bucket pacing, and disabled-source gates;
- repository interfaces and the existing source-aware SQLite schema;
- scoped settings contracts/catalog and source contribution registries;
- source-bound cookie contracts/parser/jar/store behavior;
- `SourceFeedStore`, which is already MAUI-free and has explicit host delegates;
- `DetailSchemaRenderer` and other pure formatting/composition logic.

The proposal cannot safely be implemented by moving directories wholesale. Material blockers include:

1. `SourceRegistryProvider` uses MAUI service location from inside `Core/`.
2. `GlobalAppStatusService`, `SourcePipelineStatus`, and notification dispatch depend on the MAUI dispatcher.
3. Settings persistence implements MAUI `IPreferences`; the already-existing `IAppDirectoryProvider` has no implementation/registration.
4. `SecretProtector` has no Linux implementation and is static rather than injectable.
5. `CurrentPlatform` has no Linux member and reports Windows on a headless Linux build.
6. `CrashReporter` depends unconditionally on Sentry and on static desktop paths; its native portions are Windows-specific.
7. UI view models mix useful logic with MAUI controls, navigation, service location, and WinUI behavior.
8. The existing unbounded queues and independent token buckets are not byte-budgeted DWRR.
9. DuckDB, server export endpoints, cgroup memory governance, server notifications, leases, scheduled analytics jobs, and server lifecycle are missing.
10. The external plan and hardening playbook are materially stale about the actual multi-source, per-source state of the codebase.

Several existing defects should be treated as extraction/hardening work rather than hidden by a project move: backlog deletion after failed enrichment, race between cookie initialization and pipeline start, asset URL/cookie validation and filename traversal, full-table known-ID scans, duplicated deferred-settings queues, and worker-state projection capped at three workers.

---

## 1. Actual Architecture Map

### 1.1 Build topology

`MostaqlK.csproj` is one multi-target MAUI executable:

- `net10.0-android`
- `net10.0-ios`
- `net10.0-maccatalyst`
- `net10.0-windows10.0.19041.0` on Windows

Relevant evidence: `D:\.Private\MostaqlK-Canary-Blazor\MostaqlK.csproj:4-17`.

The project uses default compile/resource globs and explicit exclusions (`:160-211`). Platform/channel files are selected by filename and preprocessing, including `*.Windows.cs`, `*.Android.cs`, `*.iOS.cs`, `*.MaciOS.cs`, `*.Canary.cs`, and `*.Stable.cs`. No `.sln` or `.slnx` exists.

Dependencies include CommunityToolkit.Mvvm, Dapper, HtmlAgilityPack, Microsoft.Data.Sqlite, SQLitePCLRaw, Sentry.Maui, MAUI Controls, and Windows ProtectedData (`MostaqlK.csproj:129-145`). A pure Engine cannot inherit that package set unchanged.

### 1.2 Composition root and lifecycle

`D:\.Private\MostaqlK-Canary-Blazor\MauiProgram.cs` is the actual composition root:

- `AppPaths.Initialize()` and `FilePreferences.Install()` run first (`:49-53`).
- MAUI app/Sentry/fonts and `IPreferences` are registered (`:102-107`).
- One policy-created singleton `HttpClient` is registered (`:108-112`). This is effectively the default-source client and is also injected into `AssetDownloadService`.
- `SqliteConnectionFactory`, `SourceRegistry`, `SourceContributionRegistry`, cookie providers, settings repository, platform enablement, repositories, Windows toast sender, FTS service, and asset service are registered (`:112-145`, `:197-206`).
- `SourceFeedStore` is registered as a singleton with repository provider plus `Application.Current?.Dispatcher` marshalling (`:146-187`).
- `SourcePipelineFactory`, `SourcePipelineOrchestrator`, `ActivePipeline`, and transient active-source pipeline members are registered (`:208-225`).
- Notification grouping/dispatch and global status are app-wide singletons (`:227-260`, `:284-285`).
- Desktop tray/startup/close/lifecycle and MAUI pages/view models are registered (`:262-304`).
- The orchestrator is resolved and cookie initialization is started without awaiting it (`:314-325`).

`D:\.Private\MostaqlK-Canary-Blazor\App.xaml.cs` owns MAUI application startup/shutdown. It restores theme/active source, runs settings-scope harvest, supports explicit design-data seeding, and defers pipeline start until onboarding/main-page appearance with a four-second fallback. The actual start is:

```csharp
services.GetRequiredService<SourcePipelineOrchestrator>().StartAll(_pipelineCts.Token);
```

Shutdown cancels the pipeline CTS and waits briefly for `SourceMorph` and `DeferredPreferences` persistence queues. It does not explicitly await `PollService.StopAsync`/`WorkerPool.StopAsync` or flush the notification grouper. This lifecycle is embedded in MAUI/window/onboarding behavior and is not a server `BackgroundService` lifecycle.

### 1.3 Source identity and registration

Core contracts:

- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceId.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceProjectId.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceDescriptor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceModule.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceDiscovery.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceEnrichment.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceStrategies.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceCapabilities.cs`

`SourceProjectId` is the composite key:

```csharp
readonly record struct SourceProjectId(SourceId Source, long ProjectId)
```

`SourceRegistry` maps site-local IDs to internal row IDs using `descriptor.InternalIdBand + siteProjectId` and reverses by subtraction (`SourceRegistry.cs:39-48`). Mostaql's band is `0`; Nafezly's is `1_000_000_000_000`. Duplicate descriptor IDs overwrite earlier registrations rather than producing a startup error (`:12-18`).

`ISourceDescriptor` is MAUI-free, but it combines several concerns: source identity, HTTP policy, persistence identity, cookies/settings container, parsing profiles/selectors/schema, facet query vocabulary, capabilities, and presentation/branding (`ISourceDescriptor.cs:11-205`). It is reusable as-is at compile level, but may be too broad for the desired final boundary.

`Core/Sources/SourceRegistryProvider.cs` is a concrete MAUI coupling inside the shared core. It accesses:

```csharp
IPlatformApplication.Current?.Services?.GetService<SourceRegistry>()
```

It must not be assumed portable merely because it resides under `Core/`.

### 1.4 Mostaql and Nafezly modules

Both sources are full modules, not filters over one Mostaql pipeline.

#### Mostaql

- `Sources/Mostaql/MostaqlSource.cs`: band `0`; default `2` requests/minute; cookie secret `cookie_mostaql`; legacy `mostaql_cookie`; settings container `mostaql`.
- `MostaqlModule.cs`: registers Mostaql descriptor, discovery, enrichment, parsing strategies, and source contributions.
- `MostaqlSourceServices.cs`: discovery/enrichment stamp source identity onto summaries, details, and owners.
- `MostaqlFetcher.cs`: injects the shared default-source `HttpClient`, selects only Mostaql's jar, manually adds its cookie header, and uses a 15-second timeout.
- Parser stack: `MostaqlParseProfile`, `MostaqlSelectors`, `MostaqlQueryVocabulary`, `ListingParser`, `DetailParser`, `StructuralExtractor`, `ParseErrors`, `ParseException`.
- Listing parser supports table/card/canonical-link fallback and extracts the first numeric segment after `/project/`.
- Detail parser is structural-first, inference-fallback, cross-validates strategies, counts actual bid rows, and preserves description line breaks.
- `IsSameSiteUrl` uses substring `Contains`, not strict URI-host validation.

#### Nafezly

- `Sources/Nafezly/NafezlySource.cs`: band `1_000_000_000_000`; minimum safe poll interval `60` seconds; default `8` requests/minute; cookie secret `cookie_nafezly`; settings container `nafezly`; `HasExecutorInfo=true`.
- `NafezlyModule.cs`: registers Nafezly descriptor, discovery, enrichment, and contributions.
- `NafezlySourceServices.cs`: stamps source identity and returns reachable gated pages honestly as `Ok` with `EnrichmentStatus.Failed` when only a title is available.
- `NafezlyFetcher.cs`: owns a client from `IHttpClientPolicyFactory`, forces UTF-8, honors `Retry-After`, retries with 5/10/20-second backoff capped at 45 seconds, surfaces 403 without retry, and disposes its client.
- Parser stack: `NafezlyParseProfile`, `NafezlySelectors`, `NafezlyQueryVocabulary`, `NafezlyStates`, `NafezlyListingParser`, `NafezlyDetailParser`, `NafezlyJsonLd`, error/exception types.
- Listing parser works on server-rendered HTML; no JavaScript browser runtime is required.
- Detail parser uses JSON-LD `JobPosting`, then meta-card fallback, then inference. Anonymous/gated facts remain null.
- `NafezlyModule` intentionally does **not** register Nafezly parsers under the same shared listing/detail strategy interfaces used by Mostaql. Doing so would let DI last-wins cross-wire Mostaql discovery to Nafezly parsing. This isolation must survive extraction.

### 1.5 Pipeline end-to-end

#### Composition

`Services/Pipeline/SourcePipelineFactory.cs:42-71` creates a complete private pipeline per descriptor:

```csharp
var queue = new DiscoveryQueue();
var tracker = new InFlightTracker();
var limiter = new TokenBucketRateLimiter(
    _settings.Get(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, descriptor.DefaultRequestsPerMinute),
    _settings.GetGlobal(SettingsKeys.SafeRequests, true));
var enrichmentService = new EnrichmentService(enrichment, limiter, _assetDownloadService);
var diffEngine = new DiffEngine.DiffEngine(new SqliteCommittedProvider(_projectRepository), new InFlightSetProvider(tracker));
var poll = new PollService(discovery, diffEngine, queue, tracker, _projectRepository, status, limiter);
var pool = new EnrichmentWorkerPool(queue, enrichmentService, tracker, _projectRepository, _ownerRepository, status, _notificationDispatcher);
```

It also seeds worker count from the global setting. Every source gets its own limiter, queue, in-flight set, poll loop, enrichment service, worker pool, and status.

`SourcePipelineOrchestrator.cs`:

- pairs discovery/enrichment implementations by `SourceId`;
- constructs one `SourcePipeline` for every descriptor with both services (`:30-49`);
- requires a pipeline for `SourceId.Default` (`:53-55`);
- attaches all statuses to `GlobalAppStatusService` but exposes only the active source (`:59`);
- loads each source's query and platform enablement at start (`:88-114`);
- starts poll and worker loops on the thread pool to avoid capturing a UI synchronization context (`:124-125`);
- propagates platform enablement to polling and workers (`:136-141`).

`ActivePipeline` resolves `GlobalAppStatusService.ActiveSource` on every access. The transient `IPollService`/`IEnrichmentService` registrations in `MauiProgram` therefore mean “currently active source,” not an arbitrary explicitly selected source.

#### Poll path

`PollService.cs`:

- loop waits for normal interval or manual-check signal (`:107-131`);
- normal polling requires enabled and not paused;
- manual check bypasses pause but **not** platform disablement (`:131`);
- `PollOnceAsync` acquires the source limiter (`:169`), fetches the listing, and runs `DiffEngine`;
- every new composite project ID is durably added to backlog, its summary/FTS row inserted, and only then its ID enqueued (`:223-229`);
- status becomes `BacklogDraining` or `Idle`.

`DiffEngine.cs:16-49` subtracts both committed and in-flight `SourceProjectId` values. This is the store-and-forget mechanism. `IKnownStateProvider` exists, but the constructor requires concrete `SqliteCommittedProvider` and `InFlightSetProvider`; a DuckDB known-state provider cannot be injected without changing this constructor or introducing another abstraction.

#### Queue, in-flight, and recovery

- `DiscoveryQueue.cs:15-16` uses `Channel.CreateUnbounded<SourceProjectId>` with multiple readers/writers.
- `InFlightTracker` uses `ConcurrentDictionary<SourceProjectId, byte>`.
- `WorkerPool.StartAsync` reads the **entire** backlog, filters to its own source, marks IDs in flight, rehydrates its queue, and spawns workers (`WorkerPool.cs:47-104`).
- `ProjectRepository.GetAllKnownProjectIdsAsync` selects all projects across all sources (`ProjectRepository.cs:282-302`). Each source's poll therefore loads the entire known-ID universe.

#### Enrichment path

`EnrichmentService.cs:24-43` acquires the source limiter, invokes `ISourceEnrichment`, and optionally downloads each attachment.

`EnrichmentWorker.cs`:

- waits while its platform is disabled before status assignment or network work (`:66-84`), holding the dequeued item and leaving its backlog row intact;
- retries failed enrichment at 1/2/4/8/15 minutes (`:17-25`, `:146-167`);
- persists owner and project details, then notifies (`:193-224`);
- releases in-flight state in `finally` (`:111-127`).

**Material recovery defect:** if all five enrichment attempts fail, `ProcessAsync` logs `MaxAttemptsExhausted` and returns without marking the database row failed (`:169-185`). `RunAsync` then unconditionally removes the project from the persistent backlog as “Success” (`:91-94`). The same happens if owner/project upsert returns an error or throws, because those failures are logged/swallowed inside `ProcessAsync`. The summary row remains, but the durable evidence/work item can disappear and later polls suppress rediscovery because the row is committed. This conflicts with the recovery intent and the backlog comment.

**Reconfiguration defect:** `WorkerPool.Reconfigure` can spawn additional workers, but decreasing the count only changes the property (`:128-148`). Already-running workers are not stopped despite the “apply live” requirement comment. `SourcePipelineStatus` hard-codes three worker slots (`:85-93`) and ignores worker indices outside `0..2` (`:257-260`, `:352-354`), while the pool accepts larger configured counts.

#### Disabled-source semantics

`PlatformEnablement` stores disabled IDs as one global atomic set, ignores unknown IDs, and prevents disabling the last enabled source (`PlatformEnablement.cs:63-85`). Its contract defines disabling as network silence, not deletion (`:13-29`).

Current behavior:

- no polling, including manual check-now;
- no enrichment dequeue/network work;
- queued items wait;
- stored projects, routes, history, and feed data remain available;
- re-enable resumes queued work.

Notification buffering also excludes disabled/muted sources, while unread badge/history intentionally still count their stored projects.

### 1.6 Persistence and search

`Infrastructure/Database/SqliteConnectionFactory.cs` is the executable schema authority:

- `CurrentSchemaVersion = 5` (`:18`);
- WAL and `busy_timeout=5000` (`:83-95`);
- rejects a database newer than the executable (`:111-116`);
- `0` bootstraps directly to current schema (`:148-151`);
- steps `1→2`, `2→3`, `3→4`, `4→5` are transactional;
- backfills missing FTS rows once per process (`:153-157`);
- creates `app_secrets` idempotently without a version bump (`:159-163`).

Numbered SQL files under `Infrastructure/Database/Migrations` are reference copies; the executable strings in `SqliteConnectionFactory` are authoritative. `0001_initial_schema.sql` is historical and is not executed on fresh installs.

Current schema:

- `projects`: internal `project_id` PK, `source_id`, `site_project_id`, summary/detail fields, `executor_name`, `client_meta`, enrichment timestamps/status;
- `owners`: internal `owner_id` PK plus `source_id`;
- `project_skills` and `assets`: keyed by internal project ID;
- `discovery_backlog`: composite PK `(source_id, project_id)`;
- `projects_fts`: FTS5 keyed by internal project ID;
- unique indexes `ux_projects_source_site` and `ux_owners_source_owner`;
- `app_secrets`: encrypted per-source secrets.

`ProjectRepository` converts composites to internal IDs, inserts summaries write-once, and inserts an FTS row immediately so pending discoveries are searchable (`:28-98`). `UpsertDetailsAsync` transactionally updates the project, owner ID, skills, asset metadata, and FTS (`:101-279`). Despite its comment, the conflict update is not restricted to rows currently `Pending`.

Child joins and several conflict targets still rely on internal IDs, so the disjoint descriptor bands remain an invariant even though composite uniqueness exists. `IAssetRepository` still accepts a bare `long projectId`, explicitly as the internal-ID exception.

`FtsQueryService` filters by `p.source_id`, clamps results to 50, and maps internal IDs back to composites. There is no current unified cross-source feed requirement.

### 1.7 Settings, cookies, secrets, and filesystem

#### Settings

- `Core/Sources/ISettingsRepository.cs`: global and per-source `Get`/`Set`/`Contains`, with legacy fallback semantics.
- `Core/Sources/ScopedSettings.cs`: centralized scope routing.
- `Core/Sources/SettingsDescriptor.cs`: rich catalog metadata including scope/default/validation and presentation facts.
- `Features/Settings/SettingsCatalog.Builtin.cs`: executable authority for keys, scopes, and defaults.
- `SettingsCatalog.cs`: compose/add/replace/patch behavior with same-specificity collision rejection.
- `SettingsScopeHarvest.cs`: one-time PerSource→Global migration.
- `Core/Platform/FilePreferencesSettingsRepository.cs`: descriptor container routing, namespaced-first reads, legacy flat fallback, lazy half-migration on first write.

Global/system values use the flat container `""`; source values use `"mostaql"` and `"nafezly"`. Important defaults include 30-second global poll interval, Mostaql 2 rpm, Nafezly 8 rpm, and two parallel detail fetches.

`FilePreferences` already serializes a container-based JSON format, but it implements MAUI `IPreferences` and uses reflection to replace MAUI's static default implementation (`FilePreferences.cs:16-86`). It cannot move unchanged into a pure Engine/Linux host. Corrupt/unreadable preferences start empty, save failures are swallowed, and writes are synchronous.

There are two deferred-persistence queues:

- `Core/Platform/DeferredPreferences.cs`: static last-wins queue with `FlushAsync`;
- `Services/SourceMorph.cs`: its own queue, with a comment acknowledging the queues should eventually converge.

An Admin host must explicitly drain persistence; a server cannot depend on MAUI shutdown doing it.

`IAppDirectoryProvider` already exists at `Core/Platform/AppPaths.cs:11-84`. No implementation or DI registration was found. `AppPaths` itself is static, has explicit Linux/XDG branches (`:376-388`, `:445-457`), derives `VersionTag` from the executing assembly, and keeps shared Data/Settings separate from version-scoped logs/crashes. Mobile branches still call `Microsoft.Maui.Storage.FileSystem`, so moving the whole class still requires separation.

#### Cookies and secrets

- `CookieParser` is pure and dependency-free.
- `CookieJar` is source-bound and selects only its own jar.
- `CookieJarProvider` resolves jars per source.
- `CookieStore` reads/writes descriptor-specific secret keys and migrates legacy cookie keys.
- `CookieStoreProvider` initializes one store per source.
- `SecretRepository` stores ciphertext in `app_secrets`.

`SecretProtector` is static partial, not an injectable `ISecretProtector` (`Infrastructure/Security/SecretProtector.cs:17-70`). Windows uses DPAPI `CurrentUser`. There is no Linux partial; protect/unprotect fails without a host implementation. Mobile uses AES-GCM with a key derived from machine name, user name, and a constant via HKDF; despite comments about secure/hardware keystores, the inspected code does not call SecureStorage or a platform keystore.

#### HTTP/assets

`HttpClientPolicyFactory` is portable and applies descriptor headers. `AssetDownloadService` remains a concrete singleton and injects the shared default-source client.

Material security/reliability findings in `AssetDownloadService.cs`:

- target is `asset.RawUrl ?? asset.Url` (`:102`);
- cookie header is attached before any same-site validation (`:120-125`);
- the only `IsSameSiteUrl` check happens after the response (`:145`);
- response bytes are fully materialized with `ReadAsByteArrayAsync` (`:127`);
- `asset.FileName` is combined directly into the cache path (`:156-159`);
- attachment requests do not acquire the source token-bucket limiter.

A malicious/compromised cross-host asset URL can therefore receive the source cookie and trigger an arbitrary outbound request. Unsanitized filenames can escape the attachment directory. These are pre-existing risks that a cloud extraction would broaden.

`MauiProgram.cs:325` starts cookie initialization fire-and-forget. Pipeline start is deferred elsewhere but not chained to cookie completion, so first polling can race authenticated cookie loading.

### 1.8 Notifications, UI state, and feed read model

#### Notifications

- `INotificationSender` is the correct portable delivery boundary.
- `NotificationGrouper` is largely portable, buckets by source, and flushes one source per toast.
- `NotificationDispatcher` depends on MAUI-dispatcher-coupled `GlobalAppStatusService`.
- Notification history is bounded to 10 and memory-only.
- `HistoryChanged` is raised without dispatcher marshalling.
- Windows toast sender is WinRT/WinAppSDK-specific and sends only when the app is ready and in the background.
- `NotificationUrlLauncher` branches between `Process.Start` and MAUI `Launcher`.
- No web/server notification sender exists.

#### UI/global state

`GlobalAppStatusService` aggregates all source statuses for tray/cross-source concerns but projects only the active source to UI consumers. It bridges events/properties through `Application.Current?.Dispatcher`. `SourcePipelineStatus` also directly uses the MAUI dispatcher.

This is material for Blazor Server: singleton observable state, event subscriptions, active-source selection, optimistic reads, and requested-query state cannot automatically be treated as safe for multiple concurrent users/circuits.

#### SourceFeedStore

`Services/SourceFeedStore.cs` is a strong direct-reuse candidate. It has no MAUI imports and accepts:

- an `ISourceFeedDataProvider`;
- `Action<Action>? marshal`;
- a clock;
- fault/diagnostic sinks.

It provides immutable per-source snapshots, volatile pointer swaps, generation checks, a 60 ms coalescing window, stale-while-revalidate, optimistic-read overlays, bounded recent/search limits of 100/50, and warm-peer prefetch (`:203-212`, `:240-297`, `:311-463`, `:521-734`).

A server singleton would share `RequestedQuery`, active refresh/cancellation, optimistic reads, and prefetch state across users/circuits. Whether the right lifetime is scoped, circuit-keyed, isolated another way, or split into immutable data plus per-client state is a boundary decision for the parent; this audit does not choose it.

#### View models and design system

Useful logic exists in `ProjectFeedViewModel`, `ProjectDetailsViewModel`, `ProjectCardViewModel`, `SettingsViewModel`, `NotificationCenterViewModel`, `OnboardingViewModel`, and `StatusBarViewModel`, but none is directly reusable as a Blazor component without separation.

Concrete MAUI/WinUI coupling includes:

- MAUI `Color`, `AppTheme`, `AppIconGlyph`, `LineBreakMode`, `ImageSource`, `FilePicker`, `Launcher`, `MainThread`;
- MAUI `Shell` and `Core.Navigation.AppRoutes`;
- `SourceRegistryProvider` and direct `IPlatformApplication.Current?.Services` resolution;
- `ConfirmationBox`, native window access, tray/startup behavior;
- dispatcher-marshalled global status/feed events;
- MAUI design-system controls and WinUI composition/animation code.

Portable patterns worth retaining include generation-guarded snapshot application, stable-order reconciliation, stale-request guards, source switching, schema/capability-driven details, optimistic-read handling, catalog composition, and per-source cookie operations.

Additional lifecycle issues:

- `ProjectFeedViewModel` has no explicit event unsubscription/disposal.
- `NotificationCenterViewModel.Dispose` unsubscribes `HistoryChanged` but not its retained global-status lambda subscription.
- `StatusBarViewModel` has no MAUI imports but uses a one-second `Timer` that assigns observable properties without dispatcher marshalling.
- `OnboardingStateService` uses static MAUI `Preferences` for its completion latch rather than `ISettingsRepository`.
- `ProjectCardViewModel.MarkAsRead` has a stale TODO claiming persistence is missing.
- `SettingsViewModel` has a stale comment claiming notification mute is not read by dispatch; current dispatch does read it.

`DetailSchemaRenderer` is pure C# over descriptors/models/formatting and is already source-linked into `ParserTests`. It is a strong direct-reuse candidate.

`IBrandTokenProvider` includes MAUI `AppTheme`; `EnrichmentBadgeStyle` mixes portable mappings with MAUI types. Most `UI/`, XAML, radar, tray, morph, and WinUI composition code is desktop-coupled and must not move into Engine/Admin as reusable backend code.

### 1.9 Diagnostics and platform abstraction

- `InteractionLogger`: static, thread-safe, best-effort, synchronous file logging through `AppPaths`; useful fault/failure observer seams; no direct MAUI/Sentry import.
- `FeedTrace`: pure/gated façade; debug defaults on, release defaults off.
- `ProcessHeartbeat`: portable process/GC metrics but static paths/crash reporter.
- `CrashReporter`: 835 lines; managed exception hooks, local logs, Sentry forwarding, Windows SEH/minidump P/Invoke. Sentry references are unconditional; native portions are guarded. It cannot move unchanged into a pure Engine.
- `TraceInteractionAttribute`/`TraceScope`: documentation attribute and static logger wrapper.
- `FinalizerFloodPolicy`, `LogDirectoryPurger`, crash-intake/reporting policies: portable and already headless-testable.
- `PlatformCapability<T>`: useful resolver pattern, but its closed `AppPlatform` set lacks Linux/server.
- `CurrentPlatform`: **no Linux enum member**; fallback is `AppPlatform.Windows` (`CurrentPlatform.cs:7-40`). A Linux Engine build would identify as Windows and could select Windows factories.
- `ChannelIdentity`: stable/canary logic is reusable, but Windows mutex/event/AUMID/startup naming is desktop-specific.
- `AppLifecycleService`: mostly portable state, but host lifecycle integration is missing.
- `IFileRevealService`/`FileRevealService`: good abstraction idea; implementations are MAUI/Windows oriented, not a Linux/Admin file-delivery solution.

### 1.10 Test/build seams

There is no solution file. Test/tool projects are independent executables.

`tools/ParserTests/ParserTests.csproj` and `tools/StressTest/StressTest.csproj` target headless `net10.0` and link exact production source files instead of referencing the MAUI project. `ParserTests` links models, source identity/descriptors/registry, parsing engines and both parser stacks, settings catalog/validator/harvest, `DetailSchemaRenderer`, `SourceFeedStore`, cookie parser, notification grouper, `InteractionLogger`, `AppPaths`, and log purger.

The 4,210-line parser harness covers:

- Mostaql current/renamed/adversarial markup, listing IDs, normalization, degenerate inputs;
- Nafezly offline fixtures and descriptor/contribution contracts;
- executor/schema rendering and facet query round-trips;
- `SourceFeedStore` coalescing, generation cancellation, row states, prefetch, optimistic reads;
- settings catalog/scope/defaults/enablement/mute;
- per-source toast grouping and source/brand/static contract checks;
- source identity and configuration documentation consistency.

`tools/DbMigrationTests` links the real `SqliteConnectionFactory` and an `AppPathsShim`. Its 783-line harness covers full v1→v5 upgrade, idempotency, fresh schema, source-blind insert rejection, composite collisions, real Nafezly-band coexistence, and v3→v5 additive upgrade. It uses throwaway databases; this audit did not run it.

`tools/CrashPathTests` links pure diagnostics/path policies and covers retention, background canvas policy, native crash policies, watchdog rules, portable extract policy, reporting budgets, crash intake/digest, finalizer floods, and first-chance storms.

`tools/StressTest` parses offline Nafezly fixtures by default and has a prohibited-for-this-audit live mode. It writes dump/stats files and uses unbounded `ReadAsStringAsync`; it is a parser stress/diagnostic harness, not the hardening playbook's memory-invariance suite.

`MostaqlK.UITests` targets Windows and uses NUnit/Appium. `ToastLab` is Windows-specific. `ErrorHandlingAudit` is a Roslyn static-analysis executable.

Moving linked files into `src/MostaqlK.Engine` will break source-link paths unless projects are converted to references or links are updated. Source-linked tests prove a subset compiles/runs headlessly, but can hide divergence from actual host DI/wiring and duplicate compilation.

---

## 2. Reuse Classification

### 2.1 Directly reusable

“Directly reusable” means source-code/contract-level reuse in a pure `net10.0` library without a MAUI/WinUI type dependency. It does **not** mean the current singleton lifetime or host wiring is automatically correct.

| Area | Files/types | Reuse notes |
|---|---|---|
| Domain models | `Models/Asset.cs`, `EnrichmentStatus.cs`, `Owner.cs`, `ProjectDetails.cs`, `ProjectSkill.cs`, `ProjectSummary.cs` | Portable records/classes; preserve source identity on summaries/details/owners. `Asset.ProjectId` is an internal row ID, not a site ID. |
| Source identity | `SourceId.cs`, `SourceProjectId.cs`, `SourceRegistry.cs` | Composite identity and band mapping are central invariants. |
| Source contracts | `ISourceDescriptor.cs`, `ISourceModule.cs`, `ISourceDiscovery.cs`, `ISourceEnrichment.cs`, `ISourceStrategies.cs`, `SourceCapabilities.cs` | No MAUI imports; descriptor breadth may warrant later separation without changing current behavior. |
| Parsing | `Core/Parsing/*`, Mostaql/Nafezly profiles, selectors, vocabularies, listing/detail parsers, structural extractor, error types | HtmlAgilityPack and domain dependencies only. Already headlessly source-linked. Resolve duplicate Nafezly JSON-LD paths before claiming one canonical implementation. |
| Details composition | `Features/Projects/ViewModels/DetailSchemaRenderer.cs` | Pure, source/capability-aware, already tested. |
| Feed read model | `Services/SourceFeedStore.cs` | Explicit host delegates; lifetime/isolation must be decided separately. |
| Diff logic | `DiffEngine.cs`, `DiffResult.cs`, `InFlightSetProvider.cs` | Portable algorithm; constructor currently requires concrete providers. |
| Pipeline primitives | `DiscoveryQueue.cs`, `InFlightTracker.cs`, `TokenBucketRateLimiter.cs` | MAUI-free, but queue is unbounded and limiter is not DWRR. |
| Repository/search contracts | `IProjectRepository.cs`, `IOwnerRepository.cs`, `IAssetRepository.cs`, `ISecretRepository.cs` | Useful storage boundaries, though known-state and asset APIs need review for DuckDB/export use. |
| Settings contracts/catalog | `ISettingsRepository.cs`, `ScopedSettings.cs`, `SettingsDescriptor.cs`, `SettingsCatalog*.cs`, `SettingsScopeHarvest.cs`, `PlatformEnablement.cs`, `NotificationMute.cs`, `SourceCadence.cs` | Preserve global/per-source scopes, fallback, defaults, and enablement rules. |
| Contributions | source contribution interfaces/registries and `NafezlySettingsContribution.cs` | Supports source-owned additions without hardcoding source IDs in shared code. |
| Cookie parsing/contracts | `CookieParser.cs`, cookie interfaces/provider abstractions | Pure parser and source selection are reusable; persistence/jar integration needs host wiring. |
| Notification contracts/grouping | `INotificationSender.cs`, `NotificationGrouper.cs`, source-aware copy helpers | Delivery is portable; dispatcher/global status are not. |
| Formatting/state helpers | Arabic formatting, notification item wrapper, worker telemetry/state models, `LayerAxis`, pure diagnostic policies | Useful small units; avoid importing their MAUI neighbors wholesale. |

### 2.2 Reusable after interface/host extraction

| Area | Current coupling | Required boundary impact |
|---|---|---|
| SQLite repositories/factory | Dapper/Microsoft.Data.Sqlite, static `InteractionLogger`, `AppPaths` via factory | Keep SQLite adapter behind repository interfaces; inject diagnostics/path provider. A DuckDB analytics store should not silently replace the transactional live store. |
| `DiffEngine` known state | Concrete `SqliteCommittedProvider` constructor dependency | Depend on `IKnownStateProvider` (or equivalent) if another provider is required; preserve composite committed/in-flight semantics. |
| Settings persistence | MAUI `IPreferences`, reflection-based static installation | Implement existing `ISettingsRepository` on a host-neutral store while preserving container names, fallback, and migration semantics. Avoid introducing a conflicting flat `ISettingsStore`. |
| App paths | Static `AppPaths`, MAUI mobile branches, assembly-version tag | Implement/register existing `IAppDirectoryProvider`; separate platform-neutral path policy from MAUI-specific access. Define Admin data/cache/log/key roots explicitly. |
| Cookie persistence | `SecretProtector` static partial and `SecretRepository` | Introduce injectable secret protection with Linux/server implementation and key lifecycle; preserve per-source secret keys and legacy migration. |
| Cookie loading | Static/provider state and fire-and-forget startup | Host must await initialization before source network work. |
| HTTP policy | Portable factory, but Mostaql uses shared client and Nafezly owns its client | Decide handler/client ownership and disposal; preserve source headers, UTF-8, retry/backoff, and jar isolation. A single handler can be shared without sharing source cookies. |
| Pipeline factory/orchestrator | Concrete repositories/status/diagnostics/notification dependencies | Reuse composition logic behind injected contracts; host lifecycle must start/stop deterministically. |
| Poll/enrichment/pool | Static diagnostics, concrete status, unbounded queue | Extract diagnostics/status sinks; fix recovery semantics before adding byte-budget/DWRR scheduling. |
| Pipeline status/global status | MAUI `Application.Current?.Dispatcher` | Introduce host-neutral state plus per-consumer notification/marshalling. Do not make one active-source singleton implicitly shared by all web users. |
| Notification dispatch | Depends on global status; sender is platform-specific | Keep `INotificationSender`; implement web/server delivery and circuit-safe history/state. |
| Feed store | Portable but currently registered singleton with MAUI marshal delegate | Choose lifetime/isolation explicitly; separate global data caching from per-circuit query/read state if needed. |
| Source modules | Portable logic, but composition is in MAUI `MauiProgram` | Provide a host composition extension that registers both modules identically and preserves Nafezly parser isolation. |
| Source registry access | `SourceRegistryProvider` uses MAUI service locator | Replace shared-core service location with constructor injection or a host-neutral accessor. |
| Settings/details/feed view-model logic | MAUI types, navigation, service location, native dialogs/files | Extract pure state/composition/use-case logic; rebuild Razor presentation and navigation. |
| File reveal/download | MAUI `Launcher`/Windows `explorer.exe` | Define server-side attachment delivery/authorization rather than reusing desktop reveal. |
| Diagnostics | Static file logger, `CrashReporter` with Sentry/Windows native code | Inject host telemetry/logging. Keep pure policies; do not move native crash hooks into Engine. |
| `AppLifecycleService` | Static logger and desktop foreground/background assumptions | Integrate with `IHostedService`/`IHostApplicationLifetime`; server has no desktop foreground/background concept. |

### 2.3 Desktop-coupled

The following should remain Desktop/MAUI/WinUI or be reimplemented specifically for Admin, not moved into a pure Engine:

- `MauiProgram.cs`, `App.xaml.cs`, `Platforms/Windows/*`, and MAUI platform bootstrap;
- XAML pages/layouts and `UI/PlatformComponents/*`, `UI/PlatformConcepts/*`;
- radar/sweep drawables, source morph transitions, radial reveal, ticker/animation guards, tray icon service;
- `AppRoutes` (`Shell`/`MainThread`), `NotificationUrlLauncher`, `WindowsToastSender*`, WinRT/WinAppSDK variations, toast AUMID/activator registration;
- `FilePreferences` MAUI interface/install mechanics;
- MAUI theme/brand provider interfaces, `EnrichmentBadgeStyle` MAUI members;
- `FileRevealService` default/Windows implementations;
- onboarding artwork/theme behavior and native confirmation/window interactions;
- settings file picker/image preview/native startup/close-to-tray sections;
- project attachment opening/local file checks;
- Windows startup, watchdog, native splash, crash forwarding, named mutex/event/AUMID behavior;
- Windows UI automation/Appium harness and `ToastLab`.

Useful **ideas** may be ported (route parameters, wizard state, grouping, formatting, schema layout), but these are not reusable Blazor components.

### 2.4 Duplicated or conflicting

| Conflict | Evidence | Impact |
|---|---|---|
| Flat `ISettingsStore` in proposal vs scoped `ISettingsRepository` in code | Refactoring plan; `Core/Sources/ISettingsRepository.cs`; `FilePreferencesSettingsRepository.cs` | A second flat store would bypass per-source settings/cookie/enablement semantics or require an adapter that effectively reproduces the existing repository. |
| “One Mostaql pipeline” in proposal vs two complete source pipelines | Refactoring plan; `SourcePipelineFactory.cs:42-71`; orchestrator | Porting only Mostaql would regress Nafezly and multi-source behavior. |
| “Missing `IAppDirectoryProvider`” in proposal | Plan; `AppPaths.cs:11-84` | It already exists but lacks implementation/registration; the real gap is host wiring and MAUI separation. |
| Two deferred-settings queues | `DeferredPreferences.cs`; `SourceMorph.cs` | Competing flush/order/shutdown behavior; one authoritative persistence path is needed. |
| Duplicate Nafezly JSON-LD parsing | Private handling in `NafezlyDetailParser.cs`; public `NafezlyJsonLd.cs` | Production uses the private implementation; helper is test-linked but has no production call site. Sanitization behavior differs (global control-character replacement vs string-literal escaping/trailing-comment tolerance). |
| Duplicated Nafezly state vocabulary | `NafezlyListingParser.StateVocabulary`; `NafezlyStates.All` | Drift risk. |
| Historical migration SQL vs executable SQL constants | `Migrations/0001..0005`; `SqliteConnectionFactory` | Reference files are not the runtime migration source; changing only them has no effect. |
| Schema docs say version 4 vs executable version 5 | `backend-ui-contract.md`; `SqliteConnectionFactory.cs:18`; migration harness | Documentation is stale; fresh/upgraded databases are v5. |
| Stale comments | Project-card read TODO; settings notification-mute comment; worker “success” comment; fresh-install test labels saying v2/v4 while asserting v5 | Comments can mislead extraction implementers; behavior/tests are authoritative. |
| Shared default-source `HttpClient` vs source-specific clients | `MauiProgram.cs:108-112`; Mostaql/Nafezly fetchers; `AssetDownloadService` | Headers/cookies/timeouts/retry ownership differ; asset service caveat is real. |
| Three-worker UI projection vs configurable pool | `SourcePipelineStatus`; `WorkerPool` | Settings can create workers the status model cannot represent. |
| Hardening playbook schema/identity vs current source-aware schema | Playbook `projects ON CONFLICT(project_id)`, `project_bids`, snapshot tables; current `projects(source_id, site_project_id)`, backlog, FTS | Playbook is a future hardening target, not a description of this database. Applying it literally would lose source identity. |
| “Skipped intervals are never replayed” vs current discovery backlog | Playbook §7; current durable backlog/rehydration | Current system intentionally preserves pending discoveries. A lease/recheck scheduler must not silently delete or suppress them. |

### 2.5 Missing for Admin / DuckDB / DWRR

No production implementation was found for:

- `MostaqlK.Engine` or `MostaqlK.Admin` projects;
- Blazor Interactive Server host, Razor UI, authentication/authorization, circuit state management;
- ASP.NET Minimal API export endpoints, CSV/NDJSON/Parquet streaming, export concurrency gates;
- DuckDB connection factory/schema/telemetry/analytics/archives/COPY exports/checkpoints;
- byte-weighted `ByteBudgetedChannel<T>`;
- anti-starvation DWRR scheduler, priority floors/quanta, cold-lane freezing;
- cgroup memory reader/governor, Linux page-cache eviction, native `malloc_trim`;
- bounded dashboard caches with explicit size limits;
- `PipelineBackgroundHost` or equivalent deterministic hosted lifecycle;
- server/web notification sender;
- Linux secret-protection implementation and key persistence/rotation;
- crash-safe work leases with `lease_until_utc`/atomic claim;
- periodic recheck scheduling with `next_recheck_at_utc` and skip-to-now semantics;
- snapshot history/`project_bids`/analytics telemetry tables described by the hardening playbook;
- parser drift telemetry in DuckDB and fallback-rate alerting;
- six-hour SQLite maintenance, DuckDB checkpoint jobs, archive jobs, disk quota guard;
- memory-invariance/soak/export stress tests and CI relative assertions;
- Docker/runtime configuration and Linux deployment assets;
- server shutdown semantics for in-flight commit, temp cleanup, WAL checkpoint, and cache eviction;
- authorization and safe delivery of downloaded attachments in a multi-user web host.

Existing partial building blocks are not equivalents:

- independent token buckets ≠ cross-source DWRR fairness;
- unbounded FIFO channels ≠ byte-budgeted backpressure;
- source worker pools ≠ priority-floor/weighted-quanta scheduler;
- SQLite WAL ≠ DuckDB analytics;
- bounded notification history/feed page limits ≠ global memory invariance;
- desktop shutdown ≠ SIGTERM-safe hosted shutdown;
- source-aware Mostaql parser cross-validation ≠ persisted DuckDB drift telemetry.

---

## 3. Invariants That Must Not Regress

### 3.1 Source identity and composite keys

1. Every externally addressed project uses `SourceProjectId(SourceId, long siteProjectId)`.
2. Mostaql and Nafezly may have the same site ID without collision.
3. `projects` uniqueness is `(source_id, site_project_id)`; backlog key is `(source_id, internal_project_id)`; owner identity is source-aware.
4. Internal ID bands remain disjoint: Mostaql `0`, Nafezly `1_000_000_000_000`.
5. Child/FTS joins continue to use internal IDs; conversions happen at repository/domain boundaries.
6. `Asset.ProjectId` and `IAssetRepository` bare IDs remain explicitly documented as internal IDs.
7. No analytics/export schema may flatten away `source_id` or treat site IDs as globally unique.
8. Source stamping remains the responsibility of discovery/enrichment boundaries even where parsers return default-source DTOs.

### 3.2 Per-source settings and cookies

1. Global/system settings remain in the flat container; source settings remain in descriptor-named containers.
2. Namespaced reads take precedence; legacy flat reads remain a fallback until first write.
3. One-time PerSource→Global harvest behavior must be preserved or deliberately migrated; reverse movement currently has no read fallback.
4. Cadence, query parameters, request rate, worker concurrency where scoped, notification mute, and cookie configuration remain source-specific as currently defined.
5. Each source's cookies use its descriptor secret key and its own jar; no cross-source cookie selection.
6. Legacy cookie migration must continue to work.
7. Secret plaintext/cookies must never be logged or included in reports/telemetry.
8. Cookie initialization must complete before network polling/enrichment in any new host.

### 3.3 Store-and-forget and crash recovery

1. Diffing must consider both committed and in-flight **composite** IDs.
2. A discovered summary/backlog row is committed before enqueue.
3. Restart rehydrates only the source's backlog and does not lose the other source's work.
4. Disabled-source work waits rather than being discarded.
5. Failed enrichment must not be treated as successful backlog completion; this is currently violated and needs an explicit decision/fix.
6. Any lease scheduler must preserve pending discovery semantics and avoid duplicate concurrent enrichment.
7. A newer database schema must still fail loudly rather than being modified unsafely.

### 3.4 Disabled-source semantics

1. At least one source remains enabled.
2. Disabled means network silence, not data/routes/history deletion.
3. Manual check-now cannot bypass platform disablement.
4. Enrichment workers wait before network work and leave durable work intact.
5. Notifications may be suppressed for disabled sources, but stored unread/history behavior must remain intentional.
6. Re-enable resumes work without requiring rediscovery.

### 3.5 Honest parsing and source capabilities

1. Nafezly parses server-rendered HTML with UTF-8 and conservative defaults.
2. Missing/gated facts remain null; a reachable but unusable detail page is not fabricated into a successful enrichment.
3. Executor metadata is rendered only when the source capability allows it.
4. Mostaql structural/inference cross-validation and authoritative proposal counting remain intact.
5. Nafezly parser registration must not overwrite Mostaql strategy registrations.
6. Source-specific URL/query/facet round-trips remain source-owned.

---

## 4. MAUI/WinUI Coupling and Linux/Cloud Incompatibilities

### 4.1 Hard compile/type coupling

- `Microsoft.Maui.Storage.IPreferences` in `FilePreferences` and settings repository.
- `Microsoft.Maui.Storage.FileSystem` in `AppPaths` mobile branches.
- `IPlatformApplication.Current` in `SourceRegistryProvider`.
- `Application.Current?.Dispatcher` in `SourcePipelineStatus` and `GlobalAppStatusService`.
- MAUI `Color`, `AppTheme`, `AppIconGlyph`, `Launcher`, `FilePicker`, `MainThread`, `Shell`, `ImageSource`, controls, handlers, and XAML.
- WinRT/WinAppSDK toast APIs and Windows composition APIs.
- `Sentry.Maui` package plus unconditional `Sentry.SentrySdk` calls in `CrashReporter`.
- Windows ProtectedData implementation and absence of Linux secret protector.
- Windows P/Invoke in crash/watchdog/native forwarding code, although some is compile-guarded.

### 4.2 Runtime/lifetime coupling

- app-wide singleton active source and status;
- UI synchronization context/dispatcher assumptions;
- foreground/background and ready-to-toast assumptions;
- onboarding/main-page-triggered pipeline start;
- shutdown persistence tied to MAUI application exit;
- static preferences/path/cookie/diagnostic state;
- desktop file reveal/open behavior;
- tray, startup, close-to-tray, watchdog, AUMID, and named mutex semantics.

### 4.3 Linux-specific blockers

1. `CurrentPlatform` reports Windows on Linux (`CurrentPlatform.cs:30-40`).
2. `SecretProtector` has no Linux implementation.
3. `IAppDirectoryProvider` has no implementation/DI registration.
4. MAUI preferences/path types prevent direct compilation of the current host-neutral-looking files.
5. `CrashReporter` requires Sentry even where native hooks are excluded.
6. Existing HTTP ownership differs by source; asset service uses the wrong shared-client boundary and lacks safe URL/path validation.
7. No server notification, authentication, authorization, export, or attachment-delivery implementation exists.
8. Existing SQLite opens WAL/busy_timeout but does not set the hardening playbook's per-connection cache cap, `synchronous=NORMAL`, or WAL autocheckpoint target.
9. Existing worker startup and known-state queries load whole tables; not safe under the playbook's memory-invariance law.
10. No cgroup-aware memory partitioning/governor exists.
11. No deterministic SIGTERM lifecycle exists.

### 4.4 Memory/query hazards relevant to extraction

- `GetAllKnownProjectIdsAsync`: unbounded all-source select and materialized `HashSet` on every source poll.
- `GetBacklogIdsAsync`: unbounded backlog select; each pool loads all sources before filtering.
- `ProjectRepository` contains full-dataset export/delete-style queries without UI `LIMIT`; these must not become Admin grid endpoints.
- Mostaql and Nafezly fetchers use `ReadAsStringAsync` without a byte cap.
- `AssetDownloadService` uses `ReadAsByteArrayAsync` without a byte cap.
- Discovery channels are unbounded.
- Parser DOM lifetime is locally scoped in many paths, but there is no enforced 2 MB response ceiling/pooled streaming reader.
- Logs are synchronous and not governed by the playbook's proposed size/retention policy.
- No export path currently streams row-by-row to Kestrel.
- No bounded server cache or cross-circuit memory budget exists.

---

## 5. Proposed-Boundary Impact Without Choosing an Architecture

### 5.1 Engine extraction

An Engine boundary would need to include or reference:

- models/source IDs/descriptors/registries;
- both source modules and parsers;
- settings/catalog/contribution contracts;
- pipeline composition/primitives and repository/search contracts;
- cookie parsing/provider contracts;
- feed data/schema composition and notification grouping;
- portable diagnostics policies and host telemetry interfaces.

It must exclude or abstract:

- MAUI service location and dispatcher state;
- MAUI preferences and mobile filesystem APIs;
- desktop crash/native hooks;
- Windows notifications, tray, startup, watchdog;
- UI controls, XAML, WinUI composition, desktop navigation/file reveal;
- static process-global lifecycle assumptions.

The existing source-linked headless harnesses are evidence that this subset is feasible. They are not proof that the whole service graph is portable.

### 5.2 Admin host

Admin needs its own composition root and hosted lifecycle. It must decide:

- singleton vs circuit/user-scoped state;
- authentication/authorization and source-operation permissions;
- settings/cookie/secret storage and key protection;
- data/cache/log/temp directories and persistence volumes;
- source pipeline start ordering after cookie/settings initialization;
- graceful stop, cancellation, backlog recovery, WAL/checkpoint behavior;
- notification delivery/history and active-source semantics;
- attachment authorization/download delivery;
- export endpoint ownership and backpressure.

It must not simply instantiate MAUI view models or reuse `Application.Current`.

### 5.3 SQLite and DuckDB

Current SQLite is the transactional live store and search index. Nothing in the snapshot establishes DuckDB as a replacement for it. A DuckDB boundary would need explicit answers for:

- live vs analytical vs snapshot ownership;
- source-aware keys and timestamp semantics;
- write path/transaction consistency;
- telemetry/parser drift events;
- archive/export reads;
- native memory limits, threads, disk spill, checkpoints, and extension availability;
- concurrent SQLite/DuckDB access and cleanup.

The hardening playbook's example schema (`live.projects`, snapshots, `project_bids`) does not match the current source-aware schema and cannot be applied literally.

### 5.4 DWRR and bounded queues

Current source isolation is a good foundation, but fairness requires new scheduling semantics. A DWRR design must define:

- what a lane represents (source, priority class, source+priority);
- weights/quanta and priority floor;
- byte cost estimation for IDs vs parsed payloads;
- interaction with durable backlog and disabled sources;
- cancellation/permit release;
- bounded channel behavior under backpressure;
- cold-lane freeze and 429/403 reaction;
- fairness under idle/busy sources and recovery.

The playbook's `ByteBudgetedChannel` example releases permits through an async iterator's `finally`; extraction should verify permit release on abandonment, cancellation before yield, completion, and consumer failure. This audit does not select an implementation.

### 5.5 Build/test topology

Adding `src/MostaqlK.Engine` and `src/MostaqlK.Admin` requires decisions about:

- solution file and project references;
- MAUI default globs excluding `src/` or project boundaries;
- TFM-specific compile symbols and stable/canary partial selection;
- resources/fonts/brand assets needed by parsers/notifications vs Desktop/Admin;
- moving source-linked tools to project references or updating links;
- preserving migration harness access to real factory source or extracting it cleanly;
- test discovery/CI and platform-specific test retention;
- package ownership so Engine does not acquire MAUI/Sentry/Windows-only dependencies;
- assembly informational version and `AppPaths.VersionTag` behavior once code moves assemblies.

No build was run, so compile success of any proposed layout remains unverified.

---

## 6. Risks and Contradictions

### High priority

1. **Backlog loss after failed enrichment/upsert.** Current worker removes durable work without a success signal and does not persist terminal failure. A cloud retry/lease system built on this would inherit silent loss.
2. **Cross-host cookie leak/SSRF and path traversal in asset downloads.** Cookie is sent before host validation; filename is unsanitized. A multi-user server increases blast radius.
3. **Linux identity fallback to Windows.** Platform capability resolution can choose incorrect factories.
4. **No Linux secret protection.** Existing encrypted cookies cannot be read/written portably without a new implementation/key strategy.
5. **Cookie initialization race.** Fire-and-forget initialization is not synchronized with first network work.
6. **Whole-table memory growth.** Known-state/backlog scans violate the hardening playbook's O(concurrency) target as data grows.
7. **Singleton UI/read-model state in Blazor.** Active source, query, cancellation, optimistic reads, and event subscriptions can leak across circuits/users.
8. **Stale proposal assumptions.** Flat settings, one pipeline, omitted Nafezly, and “missing” directory abstraction would cause direct regressions if followed literally.

### Medium priority

9. Worker-count decrease does not stop workers; status ignores workers above index 2.
10. Two deferred-settings queues create ordering/flush ambiguity.
11. Duplicate Nafezly JSON-LD implementations can drift; only one is production-wired.
12. `SourceRegistry` silently overwrites duplicate descriptor IDs.
13. Mostaql `IsSameSiteUrl` substring validation is not a security boundary.
14. `UpsertDetailsAsync` can overwrite previously enriched rows despite the documented pending-only exception.
15. Unbounded HTTP bodies and attachment byte arrays lack size ceilings.
16. Asset downloads bypass the source limiter.
17. Event disposal is incomplete in feed/notification view models.
18. Static diagnostics and process-global crash handlers are unsuitable for per-host/circuit isolation.
19. Test harnesses source-link files and can diverge from real DI/build wiring.
20. No solution/build topology exists for Engine/Admin.

### Documentation contradictions

- V3 backend contract says schema v4; code/harness use v5.
- External refactoring plan predates current multi-source settings/pipeline/feed/contribution behavior.
- Hardening playbook describes a different, future analytics schema and lifecycle.
- `0001_initial_schema.sql` is historical; fresh installs do not execute it.
- Several inline comments no longer match behavior.
- `docs/UNITS.md` correctly identifies `SourceFeedStore` as headlessly testable but also documents MAUI units that must not be mistaken for reusable Blazor components.

---

## Raw Evidence

### A. Documents read in full

- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\base\structure.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\base\product\README.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\base\tech\README.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v1\product\README.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v1\tech\README.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v3\backend-ui-contract.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v3\product\multi-source-requirements.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v3\animation-safety.md`
- `D:\.Private\MostaqlK-Canary-Blazor\.repertoire\.steering\v1\product\configuration-reference.md`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\UNITS.md` (read in three chunks, all 537 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_blazor_admin_refactoring_plan.md`
- `D:\.Private\MostaqlK-Canary-Blazor\docs\requirements\mostaql-scraper\mostaqlk_scraper_consistency_hardening_playbook.md` (all 870 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\AGENTS.md`

V2 documentation was intentionally ignored per repository instructions. Other agents' reports were not read or edited.

### B. Build/composition/domain/source files read in full

- `D:\.Private\MostaqlK-Canary-Blazor\MostaqlK.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\MauiProgram.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\App.xaml.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\Asset.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\EnrichmentStatus.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\Owner.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\ProjectDetails.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\ProjectSkill.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Models\ProjectSummary.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceId.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceProjectId.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceRegistry.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceRegistryProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceDescriptor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceModule.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceDiscovery.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceEnrichment.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISourceStrategies.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceCapabilities.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlSource.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlModule.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlSourceServices.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlFetcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlySource.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlyModule.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlySourceServices.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlyFetcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Contributions\NafezlySettingsContribution.cs`

### C. Pipeline/status files read in full

- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\SourcePipelineFactory.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\SourcePipelineOrchestrator.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\SourcePipeline.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\ActivePipeline.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\PollService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\IPollService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\EnrichmentService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\IEnrichmentService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiscoveryQueue.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\InFlightTracker.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\TokenBucketRateLimiter.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiffEngine\DiffEngine.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiffEngine\DiffResult.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiffEngine\IKnownStateProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiffEngine\InFlightSetProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\DiffEngine\SqliteCommittedProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\WorkerPool\WorkerPool.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\WorkerPool\EnrichmentWorker.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Pipeline\SourcePipelineStatus.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\GlobalAppStatusService.cs`

### D. Persistence/settings/filesystem/security/HTTP files read in full

- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\IProjectRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\IOwnerRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\IAssetRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\ISecretRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\SqliteConnectionFactory.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\ProjectRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\OwnerRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\AssetRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\SecretRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\RowMaps.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\SearchIndex\FtsQueryService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\Migrations\0001_initial_schema.sql`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\Migrations\0002_add_source_identity.sql`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\Migrations\0003_add_source_unique_keys.sql`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\Migrations\0004_add_executor.sql`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\Migrations\0005_add_client_meta.sql`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ISettingsRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\ScopedSettings.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SettingsDescriptor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\PlatformEnablement.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\NotificationMute.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Sources\SourceCadence.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\FilePreferences.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\FilePreferencesSettingsRepository.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\DeferredPreferences.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\AppPaths.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Settings\SettingsCatalog.Builtin.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Settings\SettingsCatalog.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Settings\SettingsScopeHarvest.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Http\CookieParser.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Http\CookieJar.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Http\CookieJarProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Http\HttpClientPolicyFactory.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Http\AssetDownloadService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\CookieStore.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\CookieStoreProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Security\SecretProtector.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Security\SecretProtector.Windows.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Security\SecretProtector.Android.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Security\SecretProtector.MaciOS.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Security\_SecretProtector.Mobile.cs`

### E. Notifications/feed/UI-state/diagnostics/platform files read in full

- `D:\.Private\MostaqlK-Canary-Blazor\Services\INotificationDispatcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\INotificationSender.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\NotificationDispatcher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\NotificationGrouper.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\NotificationProbe.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Notifications\WindowsToastSender.Windows.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Notifications\NotificationUrlLauncher.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\SourceFeedStore.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\SourceMorph.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Projects\ViewModels\ProjectFeedViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Projects\ViewModels\ProjectCardViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Projects\ViewModels\ProjectDetailsViewModel.cs` (all 782 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Projects\ViewModels\DetailSchemaRenderer.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Navigation\AppRoutes.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Layers\LayerAxis.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\UI\DesignSystem\BrandTokens\IBrandTokenProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\UI\DesignSystem\BrandTokens\SourceBrandTokenProvider.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\UI\DesignSystem\Badges\EnrichmentBadgeStyle.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\AppLifecycleService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\IFileRevealService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\FileRevealService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Settings\ViewModels\SettingsViewModel.cs` (all 1,329 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Settings\ViewModels\SettingsGroupViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Projects\ViewModels\StatusBarViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Notifications\ViewModels\NotificationCenterViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Notifications\ViewModels\NotificationItemViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Features\Onboarding\ViewModels\OnboardingViewModel.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Onboarding\OnboardingStateService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\StartupService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\CloseBehaviorService.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Diagnostics\InteractionLogger.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Diagnostics\FeedTrace.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Diagnostics\ProcessHeartbeat.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Diagnostics\CrashReporter.cs` (all 835 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\Services\Diagnostics\TraceInteractionAttribute.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Diagnostics\FinalizerFloodPolicy.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\WorkerTelemetry.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Services\WorkerState.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\CurrentPlatform.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\PlatformCapability.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\ChannelIdentity.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Platform\LogDirectoryPurger.cs`

### F. Parsing files read in full

Shared:

- `D:\.Private\MostaqlK-Canary-Blazor\Core\Parsing\FieldInferenceEngine.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Parsing\HtmlStructureEngine.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Parsing\ParseProfile.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Core\Parsing\SelectorMap.cs`

Mostaql:

- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlParseProfile.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlSelectors.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\MostaqlQueryVocabulary.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\Parsing\ListingParser.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\Parsing\DetailParser.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\Parsing\StructuralExtractor.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\Parsing\ParseErrors.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Mostaql\Parsing\ParseException.cs`

Nafezly:

- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlyParseProfile.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlySelectors.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlyQueryVocabulary.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\NafezlyStates.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Parsing\NafezlyListingParser.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Parsing\NafezlyDetailParser.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Parsing\NafezlyJsonLd.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Parsing\NafezlyParseErrors.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\Sources\Nafezly\Parsing\NafezlyParseException.cs`

### G. Test/build harness files read

Full project files:

- `D:\.Private\MostaqlK-Canary-Blazor\MostaqlK.UITests\MostaqlK.UITests.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\ParserTests\ParserTests.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\DbMigrationTests\DbMigrationTests.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\CrashPathTests\CrashPathTests.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\StressTest\StressTest.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\ToastLab\ToastLab.csproj`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\ErrorHandlingAudit\ErrorHandlingAudit.csproj`

Full harness programs:

- `D:\.Private\MostaqlK-Canary-Blazor\tools\DbMigrationTests\Program.cs` (783 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\tools\DbMigrationTests\AppPathsShim.cs`
- `D:\.Private\MostaqlK-Canary-Blazor\tools\CrashPathTests\Program.cs` (448 lines)
- `D:\.Private\MostaqlK-Canary-Blazor\tools\StressTest\Program.cs` (228 lines)

Partial/targeted harness inspection:

- `D:\.Private\MostaqlK-Canary-Blazor\tools\ParserTests\Program.cs`: entry point/test inventory (`:1-190`), source/brand/config contract sections (`:3800-4210`), and targeted searches across the 4,210-line file. The entire 4,210-line file was not re-read line-by-line in this continuation.
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\ProjectRepository.cs`: full behavioral read plus targeted SQL/query inspection.
- `D:\.Private\MostaqlK-Canary-Blazor\Infrastructure\Database\SqliteConnectionFactory.cs`: full behavioral read plus targeted schema/pragma inspection.

### H. Read-only searches performed

Searches covered:

- `Microsoft.Maui`, `Application.Current`, `MainThread`, WinRT/Windows/Sentry references;
- `IAppDirectoryProvider`, `ISettingsStore`, `ISecretProtector`, DuckDB, DWRR, byte-budgeted channel, cgroup governor, hosted pipeline, web notification;
- `ReadAsStringAsync`, `ReadAllBytes`, unbounded channels, known-state/backlog queries;
- DI registrations, source identity mapping, settings routing, platform fallback, asset URL/path handling;
- migration/schema version and test harness inventory.

No matching production DuckDB/DWRR/byte-budget/cgroup/hosted-pipeline implementation was found. Matches were proposal/design documents and the existing `IAppDirectoryProvider` declaration.

---

## Findings

1. **The reusable engine already exists in substance.** Models, source contracts, both source modules/parsers, pipeline mechanics, scoped settings, cookie isolation, repository contracts, feed read model, and schema rendering are substantial portable assets.
2. **The proposal's baseline is stale.** It omits Nafezly, current per-source pipelines/settings/cookies, `SourceFeedStore`, contribution registries, source-scoped FTS, and the existing directory-provider contract.
3. **Wholesale movement is unsafe.** MAUI service location, dispatchers, preferences, paths, secrets, diagnostics, lifecycle, and UI state are spread across `Core/`, `Services/`, and view models.
4. **Source invariants are non-negotiable.** Composite identity, internal-ID bands, per-source settings/cookies, durable store-and-forget work, and disabled-source network silence must survive every boundary.
5. **Current recovery has a concrete loss path.** Failed/exhausted enrichment and failed upserts can still cause backlog deletion without a persisted terminal failure.
6. **Current Linux portability is blocked independently of project layout.** Windows platform fallback, missing Linux secret protector, MAUI preferences/path types, and Sentry/native diagnostics are hard issues.
7. **Current queues/limiters are not DWRR.** They provide source isolation and independent pacing only. Byte-budgeted backpressure, weighted fairness, priority floors, and cold-lane behavior are new work.
8. **DuckDB/server operations are new work.** No analytics schema, connection factory, export API, memory governor, hosted lifecycle, server notification, or memory-invariance test suite exists.
9. **Blazor lifetime semantics are a first-class design question.** App-wide singletons and active-source projection cannot be carried over without addressing concurrent circuits/users and event disposal.
10. **The highest-risk pre-existing issues should be resolved before or during extraction:** asset cookie/host validation and filename sanitization, cookie-start ordering, backlog success signaling, whole-table scans, duplicate persistence queues, and worker-state count mismatch.
11. **Headless source-linked tests prove portability of a subset, not host correctness.** Engine/Admin introduction must update test references and add DI/lifecycle/Linux coverage.
12. **No architecture is selected by this audit.** The evidence supports an incremental extraction around existing contracts, but the parent must decide boundaries, lifetimes, storage ownership, security, and scheduling.

---

## Open Questions / Blockers

1. What is the authoritative Engine boundary: source contracts only, full pipeline, SQLite adapter, feed read model, or all portable behavior?
2. Is SQLite remains the sole transactional store, and what exact role does DuckDB own: telemetry, snapshots, analytics, archives, exports, or some combination?
3. How will source-aware identity map into DuckDB tables, snapshots, exports, and any lease/recheck scheduler?
4. What lifetime/isolation model will Admin use for active source, `SourceFeedStore`, global status, notification history, settings VM state, and circuit subscriptions?
5. Is Admin single-user or multi-user? What authentication, authorization, CSRF/export protections, and per-source permissions are required?
6. How will server secrets/cookies be protected, where keys live, how they rotate, and how existing DPAPI/mobile ciphertext is migrated or handled?
7. Should `IAppDirectoryProvider` be implemented as the sole path boundary, and what are the Linux data/cache/log/temp/key layouts?
8. How will startup guarantee settings/cookie/database readiness before polling begins?
9. What is the terminal failure policy for enrichment: retain backlog, persist `Failed`, schedule recheck, or dead-letter? What is the maximum age/attempt policy?
10. How should current backlog semantics interact with the playbook's lease and “skip-to-now” requirements?
11. What exactly is a DWRR lane, what are its weights/quanta/floors, and how are byte costs estimated and permits released on cancellation?
12. How will disabled sources participate in fairness/backpressure without network work or work loss?
13. How should `DiffEngine` depend on known-state providers so SQLite/DuckDB can be substituted without losing committed+in-flight suppression?
14. Which Nafezly JSON-LD implementation is canonical, and how will fixture compatibility be preserved while removing duplication?
15. Which deferred-settings queue is authoritative, and when does Admin flush it?
16. How should worker count, live reconfiguration, cancellation, and status projection be reconciled?
17. What server-side attachment delivery model replaces desktop file reveal, and how are URL validation, authorization, size caps, and filenames handled?
18. Which diagnostics belong in Engine vs Desktop vs Admin, and what replaces static `CrashReporter`/`InteractionLogger` dependencies?
19. How will stable/canary filename selection, assembly version tags, resources/fonts, and MAUI default globs behave after files move?
20. Will tests move to project references, and what new Linux/DI/lifecycle/security/memory tests are required before deployment?
21. Which proposal documents are authoritative when they conflict with current V1/V3 behavior, and who will update the stale schema/settings/pipeline assumptions?
22. What are the actual container memory/disk/CPU budgets and retention requirements? The playbook's exact numbers are proposals, not validated configuration.

---

## Suggested Next Actions for Parent

1. **Freeze the invariant checklist in Section 3** and use it as acceptance criteria for every extraction/hardening change.
2. **Correct the implementation baseline** in the refactoring plan before assigning work: two sources, scoped settings, existing directory contract, current feed/contribution/FTS behavior, schema v5.
3. **Decide the boundary/lifetime questions first**, especially SQLite vs DuckDB ownership, Admin user model, and circuit isolation. Do not start with directory moves.
4. **Create a dependency map from the portable subset** using the existing headless source-link lists as candidates, then verify it with an actual pure `net10.0` compile in an authorized implementation task.
5. **Introduce host-neutral seams incrementally**: path provider, settings repository implementation, secret protector, diagnostics sink, dispatcher/marshalling, registry access, known-state provider.
6. **Fix or explicitly schedule the pre-existing high-risk defects**: backlog success/failure signaling, asset host/cookie/path validation, cookie initialization ordering, whole-table scans, duplicate deferred queues, and worker-count projection.
7. **Preserve source-module registration isolation**, especially Nafezly's deliberate non-registration under Mostaql's shared parser strategies.
8. **Choose one canonical Nafezly JSON-LD implementation** and one state vocabulary, with fixture-backed parity tests.
9. **Design DuckDB and DWRR as new capabilities**, not as renames of SQLite repositories/token buckets. Specify source-aware keys, memory limits, lane semantics, byte accounting, cancellation, and recovery.
10. **Build Admin lifecycle/security explicitly**: hosted start/stop, readiness ordering, graceful cancellation, authentication/authorization, secret key handling, notification delivery, attachment delivery, and streaming exports.
11. **Update build/test topology** only after boundaries are stable: solution, project references, TFM/partial selection, MAUI exclusions, resources, and CI.
12. **Add behavioral verification beyond current harnesses**: DI parity for both sources, disabled-source forced-check behavior, cookie-before-poll ordering, failed-enrichment backlog retention, multi-circuit isolation, Linux secret/path behavior, bounded queue cancellation, DWRR starvation tests, and memory-invariance ingest/export tests.
13. **Do not deploy or run live scrapes/migrations as part of extraction verification** without separate explicit authorization and a safe fixture/test database plan.
