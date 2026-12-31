# Seams & Boundaries Architecture

> "Date the third party, don't marry it." Every external capability, vendor
> library, and native platform SDK is sealed behind one project-owned seam,
> protected by import and markup walls, and enforced via Baseline + Ratchet
> gates.
> Binding Topology ADR:
> [`../decisions/repository-topology.md`](../decisions/repository-topology.md)
> · Host-Split ADR:
> [`../decisions/desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md)
> · Enforcement Register: [`gates-architecture.md`](gates-architecture.md).

---

## 1. Seam Doctrine & The One-File Swap Test

1. **Name by purpose, never by vendor:** Consumers depend on project vocabulary
   (`ITokenMint`, `ISecretProtector`, `INotificationSender`, `AdminChartPanel`,
   `LessonRepository`), never vendor names.
2. **One seam per capability:** Two wrappers for the same external library mean
   swaps never complete.
3. **Types are seams too:** External DTOs (`PocketBase` `LessonsResponse`,
   `HtmlNode`, `MudBlazor` enums, `Microsoft.UI.Xaml.UIElement`) must never
   leak into domain models, feature ViewModels, or shared Razor/XAML pages.
4. **The Swap Test:** If replacing a vendor library or native SDK touches more
   than its designated seam file(s) and DI composition root, the seam is broken.

---

## 2. Five-Tier `.NET 11` DAG & Target Host Isolation

Compile-time `<ProjectReference>` boundaries (`TopologyBoundaryGate`) enforce
upward-blindness across tiers:

| Tier                | Projects                                                                                           | Allowed Outbound Deps                                                                                                                                 | Prohibited                                                                                                                                         |
| ------------------- | -------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| **`packages/`**     | `MostaqlK.Types`, `MostaqlK.Foundation` (plus Wave-2 `MostaqlK.Maui.Shared`)                       | `Foundation` -> `Types`; `Maui.Shared` -> `Types`, `Foundation`, `Capabilities`, `Runtime`                                                            | Neutral `Types`/`Foundation` may NEVER reference `apps/`, `capabilities/`, `sources/`, `runtime/`, or external NuGet packages                      |
| **`capabilities/`** | `MostaqlK.Capabilities`                                                                            | `packages/MostaqlK.{Types,Foundation}` only                                                                                                           | **Zero I/O, zero NuGet:** no SQLite, DuckDB, `HttpClient`, `HtmlAgilityPack`, Hangfire, MAUI, Blazor, or OS APIs                                   |
| **`runtime/`**      | `MostaqlK.Runtime`                                                                                 | `packages/MostaqlK.{Types,Foundation}`, `capabilities/`                                                                                               | Never references `sources/*` or `apps/*`; never imports UI frameworks (`CommunityToolkit.Mvvm`) or HTML scrapers (`HtmlAgilityPack` — see §4 debt) |
| **`sources/`**      | `MostaqlK.Sources.{Mostaql,Nafezly}`                                                               | `packages/`, `capabilities/`, `runtime/`                                                                                                              | Never references sibling `MostaqlK.Sources.*` or `apps/*`                                                                                          |
| **`apps/`**         | `apps/desktop` + `apps/mobile` (sharing `packages/MostaqlK.Maui.Shared`), `apps/admin`, `apps/web` | `.NET` apps -> `capabilities/`, `sources/`, `runtime/`, `packages/` (plus `MostaqlK.Maui.Shared` for both MAUI heads); `apps/web` -> zero `.NET` deps | Zero cross-app imports (`desktop` <-> `mobile` <-> `admin` <-> `web`); reusable cross-surface domain scoring must live in `capabilities/`          |

> Both `apps/desktop` and `apps/mobile` remain `.NET 11 MAUI` composition heads
> sharing `packages/MostaqlK.Maui.Shared` and all lower `.NET` tiers — they are
> separate executable host targets, not different UI frameworks.

---

## 3. Complete Seam Inventory (Audit Status & Swap Targets)

Every external library and platform SDK in `Directory.Packages.props`,
`apps/desktop`, `apps/mobile`, `apps/admin`, and `apps/web` maps to one owned
seam:

| Capability                       | Vendor / SDK                                                               | Kind      | Designated Seam & Public Name                                                                                               | Wall(s)                                             | Audit Status & Baseline Debt                                                                                                                                      |
| -------------------------------- | -------------------------------------------------------------------------- | --------- | --------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **HTML Scraping**                | `HtmlAgilityPack`                                                          | Vendor    | `sources/MostaqlK.Sources.*/Parsing/` behind `ISourceModule`                                                                | Import wall (`sources/` only)                       | **LEAKING:** 48 hits in `runtime/` (`HtmlStructureEngine.cs`, `FieldInferenceEngine.cs`) — extract `IHtmlDocumentAdapter` or move parser helpers behind seam      |
| **MVVM Observable Base**         | `CommunityToolkit.Mvvm`                                                    | Framework | UI ViewModels (`MostaqlK.Maui.Shared`, `apps/{desktop,mobile}`)                                                             | Import wall (UI tier only)                          | **LEAKING:** 22 hits in `runtime/Services/Pipeline/SourcePipelineStatus.cs` — replace with plain `INotifyPropertyChanged` / snapshot events                       |
| **SQLite + Dapper**              | `Microsoft.Data.Sqlite`, `Dapper`                                          | Vendor    | `runtime/Infrastructure/Database/` + `apps/admin/Persistence/`                                                              | Import wall                                         | **SEALED in `runtime/`**; **LEAKING in `apps/admin`:** 14 Admin files outside `Persistence/` (Analytics, Ingestion, Health, Audit, `Program.cs`)                  |
| **Analytics Engine**             | `DuckDB.NET.Data.Full`                                                     | Vendor    | `apps/admin/Analytics/DuckDbAnalyticsProjection*` behind query readers                                                      | Import wall                                         | **MOSTLY SEALED:** 67 hits in `Analytics/`; 8 minor refs in config/health/UI display (`AdminOptions`, `MaintenanceJobs.razor`, etc.)                              |
| **Background Jobs**              | `Hangfire.*`                                                               | Vendor    | `apps/admin/Hangfire/` + `Jobs/` behind `IJobScheduler` / dispatchers                                                       | Import wall                                         | **LEAKING:** 84 hits across 18 Admin files including 3 Razor components (`MaintenanceJobs`, `SettingsEditor`, `StorageHealth`)                                    |
| **Admin UI Kit**                 | `MudBlazor`                                                                | Framework | `apps/admin/Components/Primitives/` (`Admin*` wrappers) + `AdminTheme`                                                      | Import + Markup wall                                | **LEAKING:** 22 `<Mud*>` hits across 6 Razor files (`SettingsEditor`, `Login`, `AdminRoutes`, `LoginLayout`, etc.) + 11 `using MudBlazor`                         |
| **Admin Charts / Icons / CSV**   | `Blazor-ApexCharts`, `Blazicons.Lucide`, `CsvHelper`                       | Vendor    | `AdminChartPanel.razor`, `AdminIcon.razor`, `ExportService.cs`                                                              | Import + Markup wall                                | **SEALED** (1 owner seam each)                                                                                                                                    |
| **Web BaaS & Validation**        | `pocketbase`, `zod`                                                        | Vendor    | `apps/web/src/lib/repositories/` + ACL mappers; `lib/validation/`                                                           | Import + Contract wall                              | **LEAKING:** `sitemap.xml.ts` queries PocketBase directly; 14 files in `features/` import generated PB DTOs (`LessonsResponse`, etc.); `zod` in 7 files           |
| **Web Content / Mail / Img**     | `marked`, `isomorphic-dompurify`, `nodemailer`, `sharp`                    | Utility   | `lib/content/markdown.ts`, `lib/mail/contact-mailer.ts`, build scripts                                                      | Import wall                                         | **SEALED** (1 owner file each)                                                                                                                                    |
| **WinUI / WinRT / P/Invoke**     | `Microsoft.UI.*`, `Windows.*`, `DllImport`                                 | Platform  | `Platforms/Windows/`, `UI/PlatformComponents/*.Windows.cs`, `UI/PlatformConcepts/*.Windows.cs`                              | Import wall (`*.Windows.cs` + `Platforms/Windows/`) | **LEAKING:** `ProjectCardWindowsLayout.Windows.cs` (in `Features/`), `App.xaml.cs:138,479`, `CrashReporter.cs` (5 P/Invokes outside `Platforms/Windows/`)         |
| **WebView WAF Mint**             | `Microsoft.Web.WebView2`, Android `WebView`                                | Platform  | `Platforms/{Windows,Android,iOS,MacCatalyst}/*TokenMint.cs` behind `ITokenMint`                                             | Import wall                                         | **SEALED** (`WafMintContract` enforces `WebView2` isolation)                                                                                                      |
| **Secret Encryption**            | `ProtectedData` (DPAPI) / AES-GCM                                          | Platform  | `SecretProtector.{Windows,Android,MaciOS}.cs` behind `ISecretProtector`                                                     | Import wall                                         | **SEALED** (note: `ProtectedData` NuGet ref leaks in `MostaqlK.csproj` until Wave-2 split)                                                                        |
| **Crash Reporting**              | `Sentry.Maui`                                                              | Vendor    | `CrashReporter.cs` + `MauiProgram.cs`                                                                                       | Import wall                                         | **MINOR LEAK:** 5 files (`NativeCrashForwarder`, `PlatformServiceRegistration`, `AppWatchdog`, `CrashReporter`, `MauiProgram`) — funnel through `ICrashTelemetry` |
| **MAUI Controls (`UNITS.md`)**   | Raw MAUI `<Button>`, `<Entry>`, `<Switch>`, `<Picker>`, `<CollectionView>` | Framework | `UI/DesignSystem/` & `UI/PlatformComponents/` (`AppButton`, `AppEntry`, `AppToggle`, `PressablePicker`, owned list wrapper) | Markup wall (`Features/**/*.xaml`)                  | **LEAKING:** 6 `<Button>`, 4 `<Entry>`, 1 `<Switch>`, 2 `<Picker>`, 5 `<CollectionView>` in `OnboardingPage`, `Profile*Layout`, `MainWindow*Layout`               |
| **Telegram Bot API**             | `Telegram.Bot`                                                             | Vendor    | `apps/telegram/Infrastructure/Telegram/TelegramBotAdapter.cs` behind `ITelegramTransport`                                   | Import wall (`TelegramSdkImportWallGate`)           | **NEW** (`feat/telegram`) — single-file import wall, zero baseline debt                                                                                           |
| **Platform API Request Signing** | Custom verifier (`RFC 9421` + `RFC 9530`)                                  | Platform  | `apps/admin/Api/Platform/IRequestSignatureVerifier` (`NoOpInternalVerifier` → `Rfc9421SignatureVerifier`)                   | Import wall                                         | **NEW** (`feat/telegram`) — seam-first, key-only tier ships Phase 1                                                                                               |
| **Managed HTTP Transport**       | `System.Net.Http` (`SocketsHttpHandler`)                                  | Framework | `runtime/.../Http/RequestsTransportPlugin.cs` behind `ITransportPlugin`                                                     | Import wall (`runtime/`)                            | **NEW** (`refactor/ladder`) — pooled handler, HTTP/2, decompression, browser headers; sole managed-HTTP owner                                                         |
| **Browser TLS/H2 Impersonation** | `Loxifi.CurlImpersonate` (locked winner)                                   | Vendor    | `apps/admin/.../LoxifiCffiHttpEngine.cs` & `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs` behind `ICffiHttpEngine` | `TransportVendorImportWallGate` (declared seam files only)   | **LOCKED** (`refactor/ladder`) — `Loxifi.CurlImpersonate 2.0.3`; zero native binaries in `MostaqlK.Runtime`                                                                  |
| **Browser Fallback Fetch**       | `Microsoft.Playwright`                                                | Vendor    | `apps/admin/.../PlaywrightElharefaBrowserFallback.cs` behind `ISourceTransportContribution` (`TransportTier.Custom`, D3) + `IElharefaBrowserFallback` | `TransportVendorImportWallGate` (declared seam files only)   | **ACTIVE** (D3) — runs strictly inside `SourceTransportPipeline` Ladder-A guards, gated by `ops.sources.elharefa_fallback.enabled` (default off) |
| **Source Bespoke Transport**     | Per-source custom HTTP stack                                            | Contract  | `sources/MostaqlK.Sources.<Site>/` `ISourceTransportContribution`                                                            | Import wall (`sources/` only)                       | **NEW** (`refactor/ladder`) — `Custom` tier plugins run inside un-overridable Ladder A guards                                                                        |
| **SQLite Write Serialization**   | `Microsoft.Data.Sqlite`                                                 | Vendor    | `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteWriteBarrier.cs` (`SqliteWriteBarrier`)                              | Import wall (`FLW-W01`: zero `DEFERRED` write txns outside barrier) | **ADR-0024** — single-writer `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` + coalescing channel; burns down 9 `AdminIngestionStore` + `Runtime`/`Telegram` `DEFERRED` txns |
| **HTTP Request Pacing Gate**     | Internal (replaces `DescriptorRequestGate`)                             | Contract  | `runtime/MostaqlK.Runtime/Services/FlowControl/FlowRequestGate.cs` (`ISourceRequestGate`)                                    | Ban wall (`FLW-W02`: `DescriptorRequestGate` / `SourceRequestGateBootstrap` banned) | **ADR-0024** — single `ISourceRequestGate` implementation across Admin, Desktop, Mobile |
| **Adaptive Rate Governor**       | Internal Strategy                                                       | Plugin    | `packages/MostaqlK.Foundation/Core/FlowControl/IFlowGovernorPlugin.cs`                                                       | Import wall (`FLW-W03`: zero concrete governor `new` in `FlowCoordinator`) | **ADR-0024** — `DualLoopGradient2AimdGovernor` / `StaticClampedGovernor` swap in 1 file + DI root |
| **Host/Device Resource Probe**   | Linux `/sys/fs/cgroup`, OS Battery/Thermal/Network APIs                 | Platform  | `IHostResourceProbePlugin` (`AnalyticsResourceProbe`, `MobileDeviceHealthProbe.{Android,iOS}.cs`)                            | Import wall (`FLW-W04`: OS SDKs confined to `Platforms/<OS>/` & `Admin/Analytics/`) | **ADR-0024** — unifies non-cgroup fallback on `GC.GetGCMemoryInfo()` and adds Mobile thermal/battery/metered Loop B probing |
| **Cloud Push Transport**         | FCM HTTP v1 / APNs HTTP/2 SDKs                                          | Vendor / Platform | `IPushChannelAdapter` (`FcmHttpV1PushAdapter.cs`, `ApnsHttp2PushAdapter.cs`) & `IPushRegistrationService` (`PushAdapter.{Android,iOS}.cs`) | Import wall (`FLW-W05`: zero `Firebase*` / `APNs*` outside designated seam files) | **ADR-0024** — one-file vendor swap per platform; enforces `MobileStoreComplianceGate` |
| **Mobile Sync Mode & UI Authority** | Internal Runtime Pipeline                                            | Internal Boundary | `IMobileSyncModeCoordinator` + `IAuthorityBus` (`FlowPolicyChanged`, `MobileSyncModeChanged`)                                | Import wall (`FLW-W06`: zero `IPollService`/`TokenBucketRateLimiter`/`WorkerPool` fields in ViewModels) | **ADR-0024** — ratchets `SettingsViewModel.cs:63-67` off direct pipeline injections onto `IAuthorityBus` |
| **Pooled Stream / Buffer Management** | `Microsoft.IO.RecyclableMemoryStream` (`4.0.1`)                    | Utility   | `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` (`PooledStreamFactory`)                             | Import wall (`FLW-W07`: `using Microsoft.IO` ONLY here; zero raw `new MemoryStream()` in 8 hot paths) | **ADR-0024 (Q4)** — sole `<PackageReference>` in `MostaqlK.Runtime.csproj`; eliminates LOH fragmentation across 8 audited HTTP/CFFI/API paths |
| **Internal API & Push HTTP Resilience** | `Microsoft.Extensions.Http.Resilience` (`11.1.0`, Polly v8)      | Vendor    | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs`                                               | Import + Isolation wall (`FLW-W08`: strictly banned in `SourceTransportPipeline`, `sources/*`, `FlowExecutionKernel`, `Capabilities`, `Foundation`; Hedging banned globally) | **ADR-0024 (Q4)** — wired solely to internal Platform API (`Telegram`, `Mobile CloudPush`) and Admin outbound Push dispatch with DI `TimeProvider` |
| **RFC 9111 Internal API HTTP Caching** | `Meziantou.Framework.Http.Caching` (`2.0.13`) + `.InMemory` (`2.0.17`) | Utility | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs`                                               | Import + Isolation wall (`FLW-W09`: banned in scraping; bans manual `_etagCache` in `PlatformApiHttpClient.cs`) | **ADR-0024 (Q4)** — bounded RFC 9111 `ETag`/`304 Not Modified` caching with DI `TimeProvider` |
| **Pooled Managed & Native HTTP Transport** | `System.Net.Http` (`HttpMessageInvoker` + `SocketsHttpHandler`) | Framework | `RequestsTransportPlugin.cs`, `HandlerBackedCffiHttpEngine.cs`, `HttpClientPolicyFactory.cs`                                 | Ban wall (`FLW-W10`: zero per-request `new HttpClient(` inside transport `SendAsync`) | **ADR-0024 (Q4)** — pooled `HttpMessageInvoker` with `EnableMultipleHttp2Connections`, `PooledConnectionIdleTimeout`, `MaxConnectionsPerServer`, and socket-level SSRF `ConnectCallback` |

---

## 4. Composition Ladders (Upward-Blindness)

Every cross-cutting join stacks cleanly without inner rings knowing outer rings
exist:

1. **MAUI UI Control Ladder:** Raw MAUI control → **Skin** (`AppButton`,
   `AppEntry`, `AppToggle`, `PressableBorder`) → **Semantics**
   (`SearchInputField`, `SettingsRow`, `LabelWithSubText`) →
   **Behavior/Platform** (`DebouncedEntry`, `PressableEffect`, `TickerGuard`).

2. **Storage Ladder:** `SqliteConnection` / `Dapper` → `DbWriteContext` +
   `WritePolicies` → Repository (`ProjectRepository`, `OwnerRepository`) →
   Cached Read Model (`SourceFeedStore` in-memory lock-free snapshot).
3. **Site Ingestion Ladder:** `ITransportPlugin` (`Requests`/`Cffi`/`Custom`/
   `Auto` via `SourceTransportPipeline` — Ladder A security+budget guards,
   Ladder B Auto escalation, `TransportAuditTrail`) → `SourceHttpRequestExecutor`
   remnants → `sources/MostaqlK.Sources.<Site>` (`ISourceModule` parsers +
   `SourceLexicon`) → `SourcePipeline` (`DiffEngine`, `WorkerPool`). See
   [`plugin-architecture.md`](plugin-architecture.md).
4. **Astro Web Data Ladder:** `PocketBase` SDK + generated types →
   `lib/repositories/*` + **Anti-Corruption Layer (`*.acl.ts`)** → Pure Domain
   Types (`src/domain/`) → `features/` views & `pages/*.astro`.
5. **Flow Execution & Internal-API Isolation Ladders (`ADR-0024`):**
   - *Flow Execution:* `Types` brands → `Foundation` (`GcraValve` / `HtbCreditPool` / `FrontierScheduler<TKey>` / `IFlowGovernorPlugin`) → `Capabilities` (`SourceTrafficProfile` / `SurfaceFlowEnvelope` / `FlowControlPolicyResolver`) → `Runtime` (`FlowCoordinator` / `FlowExecutionKernel<TKey, ...>` / `FlowRequestGate`) → Host Thin Adapters.
   - *Internal API vs. Scraping Isolation:* External scraping (`SourceTransportPipeline` → `RequestsTransportPlugin` / `ICffiHttpEngine` → `PooledStreamFactory`) stays strictly isolated from Internal API & Push (`InternalApiHttpClientBuilder` → `Meziantou` RFC 9111 Cache → `Polly v8` Retry/CircuitBreaker/Timeout → DI `TimeProvider`). See [`flow-control-architecture.md`](flow-control-architecture.md).

---

## 5. The Two Walls & Baseline + Ratchet Migration Plan

Enforcement follows **Baseline + Ratchet** (per
[`desktop-mobile-host-split.md`](../decisions/desktop-mobile-host-split.md)):

- **New Code (Hard-Zero):** Any *new* file or new line importing a sealed
  vendor outside its seam (Import Wall) or placing raw `<Mud*>` / raw MAUI
  primitives `<Button>`/`<Entry>`/`<Switch>`/`<Picker>` in Feature views
  (Markup Wall) fails CI immediately (`VendorImportWallGate`, `MarkupWallGate`,
  `NativeSdkWallGate` in Wave 2).
- **Existing Debt (Disjoint Burn-Down Batches):**
  1. **Batch A (`runtime/` purity):** Decouple `SourcePipelineStatus.cs` from
     `CommunityToolkit.Mvvm` and wrap
     `HtmlStructureEngine`/`FieldInferenceEngine` behind an HTML-node adapter
     so `runtime/` has zero UI toolkit or scraper leakage.
  2. **Batch B (MAUI native & markup leaks):** Move `CrashReporter.cs`
     P/Invokes and `App.xaml.cs` WinUI window hooks into `Platforms/Windows/`;
     replace `ProjectCardWindowsLayout.Windows.cs` cursor reflection with
     `PressableEffect`; swap raw MAUI tags in `OnboardingPage`,
     `Profile*Layout`, and `MainWindow*Layout` for `UNITS.md` wrappers.
  3. **Batch C (Admin `MudBlazor` & `Hangfire` & `Dapper`):** Wrap `<Mud*>`
     behind `Admin*` UI components; extract `IJobScheduler` / persistence
     facades out of Razor pages and `Analytics/`/`Ingestion/` direct
     `SqliteConnection` calls.
  4. **Batch D (Web `PocketBase` ACL):** Route `sitemap.xml.ts` through
     `LessonRepository`; map PocketBase DTOs to domain types inside
     `lib/repositories/` before `features/` consumes them.

---

## 6. Intra-App Live Authority (`IAuthorityBus`) & OCP Source Contracts

### 6.1 `IAuthorityBus` Remediation Contract (Critical Audit Gap)

- **Current Defect:** `IAuthorityBus`
  (`packages/MostaqlK.Foundation/Authority/`) and `InProcessAuthorityBus`
  (`runtime/MostaqlK.Runtime/Authority/`) are registered in DI, yet have **0
  production subscribers** (`AuthorityBusTests.cs` only). Today,
  `SettingsViewModel`
  (`packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/`) directly
  injects `SourcePipelineOrchestrator`, `WorkerPool`, `TokenBucketRateLimiter`,
  `IPollService`, `NotificationGrouper`, and `IServiceProvider`, while Admin
  Razor components call `PipelineCoordinator` and `ICookieStoreProvider`
  directly, plus 79 ad-hoc C# `event` fields across 37 files.
- **Target Invariant:** Static UI/Settings screens act strictly as **Writers**
  publishing typed immutable signals (`SourceEnablementChanged`,
  `NotificationPolicyChanged`, `SessionCookiesInvalidated`,
  `FeatureFlagOverridden`) onto `IAuthorityBus`. Long-running **Enforcers**
  (`SourcePipelineOrchestrator`, `NotificationDispatcher`, `CookieJarProvider`,
  `IngestionBackgroundService`) subscribe at host startup, isolate subscriber
  faults via `InteractionLogger.Failure` / `TickerGuard`, and re-read snapshot
  state at cycle boundaries.

### 6.2 Per-Source OCP & Unused Capabilities

- **Fix concrete source leak:**
  `apps/admin/src/MostaqlK.Admin/Contracts/PlatformContracts.cs:115–161`
  hardcodes `MostaqlPlatformDescriptor` and `NafezlyPlatformDescriptor`
  (`NafezlySource.Instance.Id`) instead of projecting dynamically from
  `ISourceRegistry` and `CapabilityEvaluator`.
- **Activate existing pure capabilities:** Wire
  [`LexiconResolver`](../../capabilities/MostaqlK.Capabilities/Core/Terminology/LexiconResolver.cs)
  (currently 0 production callers) and
  [`CapabilityEvaluator`](../../capabilities/MostaqlK.Capabilities/Core/Capabilities/CapabilityEvaluator.cs)
  (currently 0 MAUI callers) into Desktop, Mobile, and Admin view presenters so
  single-source native vs. multi-source neutral terms and
  `Full`/`Partial`/`Unavailable` badges come from one source of truth.
- **`/ff` scale × `/fc` full matrix:** The flag evaluator gains the
  `IFeatureFlagSource` Date-Don't-Marry seam (`SettingsFeatureFlagSource`,
  `SqliteFeatureFlagRepository` in Admin, `RemoteFlagSource` in Telegram) so a
  future SaaS provider swaps in one file. `CapabilityEvaluator.EvaluateEffective`
  composes the `/ff` gate inside `/fc` evaluation (kill switch ⇒ uniform
  `DisabledByFlag`), and every surface consumes flags/capabilities only through
  per-tier Domain Facades — never `IFeatureFlagEvaluator.IsEnabled` or raw
  manifest lookups in views/handlers (enforced by `FacadeBoundaryGate` G10).
