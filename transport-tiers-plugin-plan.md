# MostaqlK 4-Tier Transport Plugin Architecture (`Requests` / `Cffi` / `Custom` / `Auto`) — Master `ladder` + `/typing` + `/api-design-patterns` Implementation Plan

> **Status:** COMPLETE — all 8 phases executed on `refactor/ladder` (worktree `MostaqlK-ladder`), 9 commits ahead of `canary-all` (`d1b23a7`…`caadcbc` + docs sweep); `quality-gate.ps1 -Quick` PASSED 7/7, `ladder_audit.py` clean
> **Base Branch:** `canary-all` (`6492ec9`, `.NET 11` `net11.0`) → create worktree branch `refactor/ladder` (earlier `canary-all-mobile` note is obsolete — that channel is retired)
> **Companion Parallel Branch:** `feat/ff-scale-fc-matrix` (Agent #1 — `ff-fc-platform-matrix-plan.md`)
> **Standards Enforced:** **`ladder`** (Fixed Tiers `13`, Attempt & Escalation `11`, Guard Clauses `04`, State/Dispatch Matrix `08`, Pure `decide`/Thin `interpret` `22`, Shadows/Totality/Golden Matrix/Mutation `15`, `ladder_audit.py`), **`/typing`** (3-tier `Primitives` / `Brands` / `Shapes`, zero raw CLR leaks), **`/api-design-patterns`** (OWASP API7/API10 upstream hardening, 3-tier HTTP retry matrix, Admin `TransportsApiModule`), **`/architecture`** (`plugin/`, `seams/`, `error/`, `db/`, `testing/`, `gates/`), **`/clean-architecture`**, **`/bugfree`**.

---

## 0. Parallel-Agent Ownership & Non-Negotiable Constraints

Two agents run in parallel off **`canary-all` (`6492ec9`)**. Respect the disjoint ownership boundary:

| Agent & Branch | Exclusive File Ownership | Shared Additive Touchpoints (Minimal Only!) |
|---|---|---|
| **Agent #2 (`refactor/ladder`) — THIS PLAN** | `packages/MostaqlK.Types/Brands/TransportBrands.cs`<br>`packages/MostaqlK.Types/Shapes/TransportShapes.cs`<br>`packages/MostaqlK.Foundation/Infrastructure/Http/TransportErrors.cs`<br>`capabilities/MostaqlK.Capabilities/Core/Transport/**`<br>`capabilities/MostaqlK.Capabilities/Core/Business/HttpFailurePolicy.cs`<br>`runtime/MostaqlK.Runtime/Infrastructure/Http/**`<br>`runtime/MostaqlK.Runtime/Infrastructure/Database/Schema/TransportStateSchemaModule.cs`<br>`sources/MostaqlK.Sources.{Mostaql,Nafezly}/*Fetcher.cs`<br>`apps/admin/src/MostaqlK.Admin/Api/Platform/TransportsApiModule.cs`<br>`apps/admin/Dockerfile` (`net11.0` fix)<br>`apps/{admin,desktop,mobile}/Platforms/**` (`ICffiHttpEngine` adapters)<br>`apps/admin/tools/ParserTests/{TransportPluginGate,TransportVendorImportWallGate}.cs`<br>`docs/decisions/transport-tiers-plugin-architecture.md`, `docs/architecture/plugin-architecture.md`, `docs/architecture/transport-ladder-rules.json` | `ISourceDescriptor.cs` (add `TransportRequirement Transport { get; }`)<br>`MostaqlSource.cs` / `NafezlySource.cs` (declare `Transport` property only)<br>`PublicAPI.Unshipped.txt` (append-only)<br>`docs/architecture/{seams,error,db,gates}-architecture.md`, `docs/TYPES_CATALOG.md` |
| **Agent #1 (`feat/ff-scale-fc-matrix`) — `ff-fc-platform-matrix-plan.md`** | `Core/FeatureFlags/**`, `Core/Capabilities/**`, `Core/Terminology/**`, `Core/Layers/**`, `AdminFeatureFlagSchemaModule.cs`, `FlagsApiModule.cs`, `apps/telegram/**`, `docs/feature-flags/**` | `PublicAPI.Unshipped.txt` (append-only), `MostaqlSource.cs`/`NafezlySource.cs` (`Attachments` manifest fix only) |

**Hard Repo Gate Constraints (Do Not Violate):**
1. **`TopologyBoundaryGate.cs`:** `Types` (0 refs, 0 NuGet), `Foundation` (`Types` only, zero I/O), `Capabilities` (`Types` + `Foundation` only, **0 NuGet**), `Runtime` (`TargetFramework=net11.0`, **platform-neutral — NEVER put RID-specific native `.dll`/`.so`/`.dylib` packages in `MostaqlK.Runtime`!**).
2. **`PublicApiAnalyzers` (`RS0016`/`RS0017`):** Every new/changed public symbol in `MostaqlK.Types` or `MostaqlK.Foundation` goes into `PublicAPI.Unshipped.txt`.
3. **`Directory.Packages.props`:** Central Package Management — `.csproj` files carry `<PackageReference Include="..." />` with **no `Version=`**.
4. **`WafMintContract.cs` & `TestV4NoSecretsAndNoTokenVocabularyInSharedCode` (`Program.cs:1489`):** Never put `"aws-waf-token"`, `"IWafTokenProvider"`, `"ITokenMint"`, `"WafToken"`, or `"gokuProps"` inside `capabilities/Core/Analysis`, `runtime/Services`, `runtime/Infrastructure/Database`, or MAUI `Features/UI/Services`. Never log secret/cookie values (only `.Length`). WebView2 stays strictly inside `*.Windows.cs`.
5. **`apps/mobile/MostaqlK.Mobile.csproj`:** Forbidden Windows packages (`WindowsAppSDK`, `WebView2`, `ProtectedData`).
6. **`PreprocessorDirectiveGate.cs`:** Ban `#if CHANNEL_CANARY`, `#if WINDOWS`, `#if ANDROID`, `#if IOS`, `#if MACCATALYST` inside method bodies — use MSBuild conditional partial files (`*.Windows.cs`, `*.Android.cs`, `*.iOS.cs`, `*.MacCatalyst.cs`).
7. **`OrphanFakeGate.cs` & `SourceHttpRequestBoundaryTests.cs`:** Keep existing whitelisted `IHttpClientPolicyFactory` test doubles passing and ensure **every redirect hop and retry acquires its own `ISourceRequestGate` permit**.
8. **Zero Source Edits Before Phase 0 Docs.**

---

## 1. Verified Audit of Current HTTP / WAF / Fetcher Stack (`file:line` Evidence)

| Area | File:Line | Verified Current Defect | `ladder` Defect Class |
|---|---|---|---|
| **HTTP/1.1 + Missing Browser Headers + No Decompression** | `runtime/.../Http/HttpClientPolicyFactory.cs` | Stock `SocketsHttpHandler` sets neither `PooledConnectionLifetime` nor `AutomaticDecompression` (`All`). `SourceHttpRequestExecutor` defaults to **HTTP/1.1**. Sends only stale `Chrome/126.0.0.0` `User-Agent`, `Accept`, `Accept-Language` (missing `Sec-CH-UA*`, `Sec-Fetch-*`, `Upgrade-Insecure-Requests`). | Missing transport tier |
| **Wasted First Hop on Cached WAF Token** | `sources/MostaqlK.Sources.Mostaql/MostaqlFetcher.cs:156` | Always sends `wafToken: null` on attempt 1 even when `_tokens` holds a valid cached token, waits for `202`/`gokuProps`, then retries. | Cost-unaware ordering |
| **Coarse `HttpFailurePolicy` Classification** | `capabilities/.../Business/HttpFailurePolicy.cs` | Returns only `(RateLimited, Missing)`. Ignores `HTTP-007` (`WafChallengeCode`), conflates `403` TLS/WAF block with `429` rate limit, detects zero Cloudflare challenges (`cf-mitigated: challenge`, `Just a moment...`, `503` JS challenge). | Conflated error classes (cannot decide retry vs escalate vs abort!) |
| **Three Uncoordinated Retry/Backoff Ladders** | `MostaqlFetcher.cs`, `NafezlyFetcher.cs`, `EnrichmentWorker.cs:229-247` | Mostaql does single WAF retry; Nafezly loops `Max429Retries = 3` (ignores `RetryAfter.Date`!); `EnrichmentWorker` blindly retries **every** error 5 times (even `404`/`403`)! Desktop & Mobile **never register `ISourceRequestGate`** on `IHttpClientPolicyFactory`. | **Retry storm / timeout stacking** (same rung retried by multiple layers!) |
| **`AssetDownloadService` Socket Churn** | `runtime/.../Http/AssetDownloadService.cs` | Creates & disposes a fresh `HttpClient` + `SocketsHttpHandler` per file download, forces `HTTP/1.1`, never attaches WAF tokens. | Resource leak + missing ladder |
| **No Terminal Rung Audit Trail** | `SourceHttpRequestExecutor` | Returns raw `HttpResponseMessage` or throws — zero record of which rungs were tried, skipped, budgeted out, or why escalation happened. | **Silent downgrade / empty audit** |
| **Hardcoded `GET` & Per-Call Executor** | `HttpClientPolicyFactory.cs:150-303` | `HttpMethod.Get` only, no custom header hook, re-allocated per call. | Blocks `Custom` transports |
| **Admin / MacCatalyst Zero WAF Solving** | `MostaqlModule.cs` | Both bind `UnavailableTokenMint`. | Missing platform fallback |
| **Stale `apps/admin/Dockerfile`** | `apps/admin/Dockerfile` | Still targets `sdk:10.0` / `aspnet:10.0` despite `net11.0` migration (`c22b3d6`). | Build drift |

---

## 2. Formal `ladder` Specification (Guarantee, Two Separated Ladders & All 7 Slots)

### 2.1 The One-Sentence Guarantee (`ladder` Step 1 — Zero `if`s)
> **"Every outbound source HTTP request passes through one total, budgeted, SSRF-safe, rate-gated transport ladder that selects the cheapest working tier, escalates deterministically on TLS/WAF friction without silent downgrades or retry storms, and returns a structured audit trail naming every rung tried and why it won or failed."**

### 2.2 Two Explicitly Separated Ladders (NEVER Muddled Into One Flat List!)

Mixing security rules, budget checks, and transport retries into one flat `if-else` list causes **severity inversion** (`allow` before `deny`) and **retry storms**. We split them structurally into two orthogonal ladders:

#### Ladder A — Fixed-Tier Security & Budget Guard Ladder (`ladder` refs `13`, `04`, `08`)
- **Nesting rule:** **`tiers outside, scopes inside`** (`deny-overrides`) — Engine-owned security tiers execute BEFORE any source preference or `Custom` plugin, so **no `ISourceModule` or `Custom` transport can ever override or bypass Tier 1 or Tier 2!**

| Fixed Tier | Owner | Exact Rungs (Executed Cost-Ascending) | Can Any Source Override? |
|---|---|---|---|
| **Tier 1: `Deny / Security`** | Engine | 1. `sec.approved_uri` (`RequireApprovedUri` / `IsSameSiteUrl` / `AttachmentContentHosts`)<br>2. `sec.https_cookies` (refuse `Cookie` header on non-HTTPS)<br>3. `sec.no_downgrade` (block HTTPS→HTTP redirect)<br>4. `sec.public_ip_only` (`PublicNetworkPolicy.IsPublicAddress` DNS re-validation on initial + **every** redirect hop — OWASP API7 SSRF)<br>5. `sec.max_redirects` (`<= 3`)<br>6. `sec.max_body_bytes` (`<= 8 MiB` `HttpContentLimits`) | **NEVER** (un-overridable `Deny`) |
| **Tier 2: `Budget / Rate`** *(checked **before** each attempt — prevents timeout stacking `N × timeout`!)* | Engine | 1. `budget.cancelled` (`CancellationToken.IsCancellationRequested`)<br>2. `budget.deadline` (`remainingMs = totalDeadlineMs - elapsedMs`; reject if `<= 0`, slice remaining time across rungs!)<br>3. `budget.cost` (`spentCost + rung.Cost <= maxCostUnits`)<br>4. `budget.retry_budget` (client retries `<= 10%` of recent traffic — `/api-design-patterns` Ch. 29)<br>5. `budget.rate_gate` (per-hop `ISourceRequestGate.WaitAsync(kind, ct)` on Admin **AND** Desktop **AND** Mobile!) | **NEVER** (caps only tighten, never loosen) |
| **Tier 3: `Dispatch`** *(Closed-set State/Dispatch Matrix, ref `08`)* | Engine | Exhaustive switch over `TransportTier`:<br>• `Requests` → `[RequestsTransportPlugin]`<br>• `Cffi` → `[CffiTransportPlugin]` (or terminal `TR-004` if `!IsAvailable`)<br>• `Custom` → `[SourceCustomTransportPlugin(CustomPluginKey)]`<br>• `Auto` → hands off to **Ladder B** | Source chooses `TransportTier` at compile time (`ISourceDescriptor.Transport`) |

#### Ladder B — `Auto` Attempt & Escalation Ladder (`ladder` refs `11`, `00`, `14`, `15`, `22`)
Strictly governs dynamic escalation **between `Requests` and `Cffi` ONLY**. All **7 Ladder Slots** locked explicitly:

| # | Ladder Slot | Exact Locked Specification |
|---|---|---|
| **1** | **Ordering Key** | Engine-owned **cost-ascending** preference order: `Requests` (`cost = 1`) → `Cffi` (`cost = 3`). If persisted `source_transport_state.active_tier == Cffi` AND `now < next_probe_at_utc`, start directly at `Cffi` (avoiding wasted doomed `Requests` probes!). When `now >= next_probe_at_utc`, emit **exactly 1 probe** on `Requests` (`cost = 1`) before falling back to `Cffi`. |
| **2** | **Matching Mode** | `first-applicable` (short-circuit on first `Clean` answer or first terminal abort). Never fall through after a terminal outcome. |
| **3** | **Combining / Escalation Rule** *(3-way error class — `ladder` ref `11`!)* | Exhaustive dispatch over `TransportSignalKind`:<br>• **`Clean`** → **WIN** (return response + audit trail; persist de-escalation if probe succeeded).<br>• **`TransientNetwork` / `Http5xx` (idempotent `GET` only — `/api-design-patterns` Ch. 29)** → **RETRY SAME RUNG** (up to `rung.MaxRetries`, bounded exponential backoff + Bugfree non-additive `Jitter`).<br>• **`WafTokenRequired` (`HTTP-007` / `202` / `gokuProps`)** → **MINT & RETRY SAME RUNG ONCE** (via `IWafTokenProvider`; pre-attach cached token on attempt 1!).<br>• **`TlsOrWafBlocked` (`cf-mitigated: challenge`, `Just a moment...`, `503` JS challenge, or `consecutive_blocks >= EscalationThreshold` `403`s)** → **ESCALATE TO NEXT RUNG (`Cffi`)** (never waste retries on `Requests`!).<br>• **`RateLimited429`** → **ABORT LADDER (return terminal w/ integer `Retry-After` seconds — Delta AND Date!)** (429 means slow down, NOT TLS block — never escalate to `Cffi`!).<br>• **`Missing` (`404`/`410`), `ClientError` (`400`/`401`/`405`/`412`), `SecurityViolation` (`TR-007`), `BudgetExhausted`, `Cancelled`** → **ABORT IMMEDIATELY (terminal, never retry, never escalate!).** |
| **4** | **Scoping** | Global engine tiers (`Ladder A`) wrap per-source preferences (`Ladder B`). Per-source `AutoLadderOptions` can tune `EscalationThreshold`, `BaseCooldown`, `MaxCooldown` inside engine-enforced min/max bounds only. |
| **5** | **Terminal Rung** *(Totality!)* | Always returns a typed value — **never** `null` or unhandled exception: `TransportAttemptOutcome.Exhausted(TransportAuditTrail Audit, TerminalReason Reason, DomainError LastError)`. Reaching terminal rung emits `TR-005` / `TR-006` / `TR-007` / `TR-008` / `HTTP-002` cleanly. |
| **6** | **Pure `decide` / Thin `interpret` Split** (`ladder` ref `22`) | **`TransportLadderDecider` & `AutoTransportLadderPolicy`** (`Capabilities`) are 100% pure: `(Facts) → (Verdict + WinningRuleId + NextAction)` — zero I/O, zero `HttpClient`, zero `DateTime.Now`, zero logs, zero exceptions!<br>**`SourceTransportPipeline`** (`Runtime`) is the **sole `interpret` boundary** performing network calls, rate gates, SQLite persistence, and telemetry. |
| **7** | **Audit Trail & Anti-Silent-Downgrade** | Every result carries **`TransportAuditTrail`** (`Winner: EffectiveTransportTier`, `WinningRuleId: LadderRuleId`, `MatchedCount: NonNegativeInt`, `Witnesses: IReadOnlyList<RungWitness>`, `TotalBudgetMs`, `SpentMs`, `SpentCostUnits`, `FactsHash`). Whenever `Winner != PreferredRung` (e.g., `Requests` escalated to `Cffi`), emit a **metric counter** (`transport_escalation_total{source,from,to,reason}`) — NOT just a log line (`ladder` ref `11`: silent downgrade!). |

---

## 3. Strict `/typing` 3-Tier Type Classification (`Primitives` → `Brands` → `Shapes`)

> *Terminology note (per `/typing` SKILL.md):* "Type Tier" means the 3-tier type-system hierarchy inside `packages/MostaqlK.Types` — distinct from "Transport Tier" (`Requests|Cffi|Custom|Auto`).

| `/typing` Tier | Location | Types (Reused or New) | Validation / Compiler-First Guarantee |
|---|---|---|---|
| **Tier 1 (`Primitives/`)** *(reuse existing — zero reinvention!)* | `packages/MostaqlK.Types/Primitives/` | `PositiveInt`, `NonNegativeInt`, `PositiveLong`, `NonEmptyString`, `LowercaseString`, `PlainBool`, `UtcInstant`, `EnumPrimitives` | Already shipped in `MostaqlK.Types`. |
| **Tier 2 (`Brands/`)** *(new)* | `packages/MostaqlK.Types/Brands/TransportBrands.cs` (+ `PublicAPI.Unshipped.txt`) | • `TransportTier` enum (`Requests`, `Cffi`, `Custom`, `Auto`)<br>• `EffectiveTransportTier` enum (`Requests`, `Cffi`, `Custom`) — **compiler proves `Auto` can never reach concrete plugins!**<br>• `ImpersonationProfile` (validated allowlist brand, e.g. `chrome_latest`, `chrome_131`, `safari_ios`)<br>• `TransportPluginKey` (lowercase `[a-z0-9_.-]{3,64}`, UTF-8 NFC normalized)<br>• `LadderRuleId` (`[a-z0-9_.-]{3,64}`, non-empty, immutable audit identifier)<br>• `TransportCostUnits` (`PositiveInt`)<br>• `DeadlineBudgetMs` (`PositiveInt`, bounded `100..120_000`)<br>• `EscalationThreshold` (`PositiveInt`, bounded `1..10`)<br>• `TransportSignalKind` (`Clean`, `RateLimited429`, `TlsOrWafBlocked`, `WafTokenRequired`, `Missing`, `ClientError4xx`, `ServerError5xx`, `TransientNetwork`, `SecurityViolation`)<br>• `RungOutcomeKind` (`Won`, `Retried`, `Escalated`, `SkippedBudget`, `SkippedUnavailable`, `AbortedTerminal`)<br>• `TransportTransitionReason` enum | Private constructors, `From`/`TryFrom`, XML `<summary>`, zero raw CLR primitives. |
| **Tier 3 (`Shapes/`)** *(new — built EXCLUSIVELY from Tier-2 Brands & nested Shapes, ZERO `Primitives/` imports!)* | `packages/MostaqlK.Types/Shapes/TransportShapes.cs` (+ `PublicAPI.Unshipped.txt`) | • `RungWitness(EffectiveTransportTier Tier, LadderRuleId RuleId, RungOutcomeKind Outcome, TransportSignalKind? Signal, TransportCostUnits CostUnits)`<br>• `TransportAuditTrail(EffectiveTransportTier? Winner, LadderRuleId WinningRuleId, IReadOnlyList<RungWitness> Witnesses, DeadlineBudgetMs TotalBudget, TransportCostUnits SpentCost)`<br>• `TransportRequirement(TransportTier Tier, ImpersonationProfile? PreferredImpersonation, TransportPluginKey? CustomPluginKey)` | Immutable `sealed record`s; satisfies `TypingTiersGate` 100%. |

---

## 4. Cross-Platform `ICffiHttpEngine` Strategy & `/api-design-patterns` Hardening

### 4.1 Per-Host `ICffiHttpEngine` Matrix (Zero Native Binaries in `MostaqlK.Runtime`!)

| Host / Target | TFM & Constraints | `ICffiHttpEngine` Strategy |
|---|---|---|
| **`apps/admin`** (`linux-x64` Docker / Railway) | `net11.0`, glibc, **`DOTNET_GCHeapHardLimit=160 MiB`**, `MALLOC_ARENA_MAX=2`, non-root `app` | **Locked by Phase 2 bounded Spike:** (a) in-process native `.so` (`Texnomic.Curl.Impersonate`, `Loxifi.CurlImpersonate`, or `Rckov/tls-client-sharp` wrapping `bogdanfinn/tls-client`) if RSS stays safely inside container cap, **OR** (b) local loopback HTTP/gRPC **sidecar container** (`tls-client` / `curl_cffi`) isolating native segfaults/memory leaks from ASP.NET Core. **1-file swap seam!** |
| **`apps/desktop` Windows** (`win-x64`) | `net11.0-windows10.0.19041.0`, `PublishSingleFile=true`, `EnableTrimAnalyzer=true` | Phase 2 Spike-verified `[LibraryImport]` P/Invoke wrapper (`curl-impersonate` or `tls-client` DLL) verified under `IncludeNativeLibrariesForSelfExtract` & trim analyzer. |
| **`apps/desktop` MacCatalyst** | `net11.0-maccatalyst` (plain `osx-arm64` dylib fails Catalyst codesign!) | `NSUrlSessionHandler` (authentic Safari/WebKit TLS & H2 fingerprint) OR `UnavailableCffiHttpEngine` (`IsAvailable = false`). |
| **`apps/mobile` iOS** (`net11.0-ios`) | Full AOT, App Store forbids unsigned `dlopen` `.dylib`, BoringSSL collisions | **`NSUrlSessionHandler`** — authentic Apple Safari/WebKit TLS & HTTP/2 fingerprint with **0 extra native binaries**, 0 collisions, 100% App Store / Full-AOT compliant! |
| **`apps/mobile` Android** (`net11.0-android`) | `minSdk 24`, multi-ABI, **16 KB page-size alignment** (Play Store Android 15+) | Default **`AndroidMessageHandler`** (Android BoringSSL/Conscrypt TLS, 0 APK bloat) with optional build-time swap slot for 16 KB-aligned NDK `.so`. |

### 4.2 `/api-design-patterns` Hardening (Upstream OWASP API7/API10 + Admin Diagnostics API)
- **Upstream consumption (OWASP API10 + API7):**
  - SSRF DNS check (`PublicNetworkPolicy`) on initial URL AND every redirect hop; HTTPS→HTTP downgrade forbidden.
  - **3-Tier HTTP Retry Eligibility (Ch. 29):**
    - *Always Retriable:* `408`, `421`, `425`, `429`, `503` (honor **`Retry-After` Delta AND HTTP-Date** capped at `45s`, plus Bugfree non-additive `Jitter`).
    - *Never Auto-Retriable on same rung:* `400`, `401`, `403`, `404`, `405`, `412`, `501` (`403` feeds Ladder B escalation, NEVER blind retries!).
    - *Maybe Retriable:* `500`, `502`, `504` (retry ONLY when `HttpMethod == Get` or request carries an `Idempotency-Key`).
  - **Bounded `8 MiB` response body cap** (`TR-008`), **10% client retry budget**, **sliced deadline budget** (no `N × timeout` stacking!).
- **Admin Operator Diagnostics API (`apps/admin/src/MostaqlK.Admin/Api/Platform/TransportsApiModule.cs`):**
  - Policy: `"Administrator"` (OWASP API5 / BFLA). Uniform `RFC 9457` `application/problem+json`, `Cache-Control: private, no-store`, BOPLA allowlisted DTOs (`UnmappedMemberHandling.Disallow`).
  - **`GET /api/v1/admin/transports`**: per-source declared `TransportTier`, current `activeTier`, `cffiAvailable`, `consecutiveBlocks`, `escalationCount`, `nextProbeAtUtc`, `lastSignalKind`, and recent witness escalation metrics.
  - **`POST /api/v1/admin/transports/{sourceId}:resetLadder`**: custom method (`:` verb), requires **`Idempotency-Key`** + SHA-256 (`409`), supports **`validateOnly: true`** dry-run (returns current vs reset preview with zero DB writes!), writes `audit_log` entry, resets `source_transport_state` cleanly to `requests`.

---

## 5. 3NF State Store, OCP 4-Extension Gate, Seams Inventory & Error Codes

### 5.1 3NF Durable State (`TransportStateSchemaModule : ISchemaModule`, `runtime.transport_state` v1)
Dumb-Store SQLite Law (`INTEGER >= 0`, `CHECK`, UTC ISO-8601 `"O"`, zero `datetime('now')`, `DbWriteContext`):

```sql
CREATE TABLE IF NOT EXISTS source_transport_state (
    source_id          TEXT PRIMARY KEY,
    active_tier        TEXT NOT NULL CHECK (active_tier IN ('requests', 'cffi')),
    consecutive_blocks INTEGER NOT NULL DEFAULT 0 CHECK (consecutive_blocks >= 0),
    escalation_count   INTEGER NOT NULL DEFAULT 0 CHECK (escalation_count >= 0),
    escalated_at_utc   TEXT NULL,
    next_probe_at_utc  TEXT NULL,
    last_signal_kind   TEXT NULL,
    updated_at_utc     TEXT NOT NULL
);
```
- Unknown/removed `source_id` rows stay **inert** (`plugin/method.md` Law #13 — never crash startup!).

### 5.2 Plugin OCP 4-Extension Gate & Seams Inventory
| Extension (`plugin/method.md` §3) | Allowed Edit | Forbidden Edit |
|---|---|---|
| 1. Add Nth source (`Requests`/`Cffi`/`Auto`) | `TransportRequirement Transport { get; }` on new `ISourceDescriptor` | Pipeline, registry, hosts, other sources |
| 2. Add Nth source with `Custom` transport | 1 `ISourceTransportContribution` inside `sources/MostaqlK.Sources.<Site>/` | Pipeline, registry, `runtime/`, other sources |
| 3. Swap `Cffi` vendor library / sidecar | **1 file** (`ICffiHttpEngine` adapter) + `Directory.Packages.props` | `CffiTransportPlugin`, `AutoTransportPlugin`, `Core/`, `sources/*` |
| 4. Add new `ImpersonationProfile` (e.g. `chrome_136`) | 1 allowlist entry + engine profile map row | Pipeline, ladder policy, source fetchers |

| Capability | Kind | Seam File / Registration | Public Name | Wall(s) | Rule Code(s) | Swap Touches |
|---|---|---|---|---|---|---|
| Managed HTTP baseline | Framework | `runtime/.../Http/RequestsTransportPlugin.cs` | `ITransportPlugin` | `TransportPluginGate` | `TP-001` | 1 file |
| Browser TLS/H2 impersonation | Vendor | `apps/*/Infrastructure/Http/*CffiHttpEngine.cs` | `ICffiHttpEngine` | `TransportVendorImportWallGate` | `TW-001` | **1 file** |
| Source bespoke transport | Contract | `runtime/.../Http/ISourceTransportContribution.cs` | `ISourceTransportContribution` | `TransportPluginGate` | `TP-002` | 1 source module |
| Adaptive tier ladder state | Utility | `runtime/.../Database/Schema/TransportStateSchemaModule.cs` | `ITransportLadderStateStore` | `RepositoryOwnershipGate` | `RO-001` | 1 repository |
| WAF JS challenge token mint | Vendor | `sources/MostaqlK.Sources.Mostaql/MostaqlWafTokenProvider.cs` | `ITokenMint` | `WafMintContract` | `WM-001` | 1 platform file |

**Error Codes (`TransportErrors.cs` — `TR-001`..`TR-008`):** `TR-001` missing/invalid `CustomPluginKey` (Throw) · `TR-002` duplicate custom plugin key (Throw) · `TR-003` `Cffi` unavailable under `Auto` (`Neither` Warning, stays on `Requests`) · `TR-004` mandatory `Cffi` unavailable on host (`Result.Err`) · `TR-005` TLS/WAF block (`TlsOrWafBlocked`) · `TR-006` `ICffiHttpEngine` failure (`Result.Err`) · `TR-007` SSRF/redirect/HTTPS-downgrade security block (`Result.Err`, never retried!) · `TR-008` response > `8 MiB` (`Result.Err`).

---

## 6. Ordered Phased Execution Plan (Phases 0 → 7)

- **Phase 0 — Documentation First:** Author ADR `docs/decisions/transport-tiers-plugin-architecture.md` (capturing the 1-sentence guarantee, Ladder A + Ladder B, all 7 slots, rejected options, and host `Cffi` matrix), `docs/architecture/plugin-architecture.md`, and declarative **`docs/architecture/transport-ladder-rules.json`** (machine-auditable by `ladder_audit.py`!). Update `seams-architecture.md`, `error-architecture.md` (`TR`), `db-architecture.md` (`source_transport_state`), `TYPES_CATALOG.md`, and `gates-architecture.md`.
- **Phase 1 — `/typing` 3-Tier Types, Pure `decide` Engine & `ISourceDescriptor` Contract:** Add `TransportBrands.cs` + `TransportShapes.cs` + `PublicAPI.Unshipped.txt`, `TransportErrors.cs` (`TR-001`..`TR-008`), pure **`TransportLadderDecider` & `AutoTransportLadderPolicy`** (zero I/O, zero clocks, zero logs!), upgraded **`HttpFailurePolicy`** (all `TransportSignalKind`s), and required `TransportRequirement Transport { get; }` on `ISourceDescriptor` (`MostaqlSource` → `Requests`, `NafezlySource` → `Auto`).
- **Phase 2 — Bounded Throwaway Spike for `Cffi` Engine (`/clean-architecture` Details):** Benchmark candidates (`Texnomic.Curl.Impersonate`, `Loxifi.CurlImpersonate`, `tls-client-sharp`, vs **Docker loopback sidecar**) in `scratch/cffi-spike/` on `win-x64` and `linux-x64` (160 MiB GC cap): JA3/JA4 echo match, peak RSS over 500 concurrent requests, `PublishSingleFile` + `EnableTrimAnalyzer`, manual redirect fidelity (`AllowAutoRedirect = false`). Lock winning adapter in ADR and delete `scratch/cffi-spike/`.
- **Phase 3 — Thin `interpret` Pipeline (`Ladder A + B`), Hardened `Requests`/`Auto`, 3NF Store & Fixes:** Implement `ITransportPlugin`, `ISourceTransportContribution`, `ICffiHttpEngine`, `UnavailableCffiHttpEngine`, `TransportPluginRegistry` (fail-loud on duplicate/missing custom keys), **`SourceTransportPipeline`** (Rings 1–4, arbitrary `HttpMethod`, sliced deadline budget, 10% retry budget, witness metrics!), hardened **`RequestsTransportPlugin`** (HTTP/2, `AutomaticDecompression = All`, `PooledConnectionLifetime = 5m`, browser `Sec-CH-UA*`/`Sec-Fetch-*` headers), `AutoTransportPlugin`, `TransportStateSchemaModule` (`source_transport_state`) + `SqliteTransportLadderStateStore`. Refactor `AssetDownloadService` to reuse pooled pipeline. Register `ISourceRequestGate` on **Desktop & Mobile**. Fix **`apps/admin/Dockerfile`** to **`11.0`**.
- **Phase 4 — Host `ICffiHttpEngine` Adapters, Source Migration & Diagnostics API:** Implement winning Admin Linux/Sidecar & Desktop Windows adapters, iOS/MacCatalyst `NSUrlSessionHandler`, Android `AndroidMessageHandler` (pin native packages in `Directory.Packages.props` ONLY in owning host `.csproj`!). Migrate `MostaqlFetcher` (**pre-attach cached WAF token on attempt 1!**) and `NafezlyFetcher` (**`RetryAfter.Date` + `Delta` + Cloudflare signal detection!**). Update `EnrichmentWorker.cs:229-247` to obey `HttpFailurePolicy` (stop blindly retrying `404`/`403`!). Implement **`TransportsApiModule`** (`GET /api/v1/admin/transports`, `POST ...:resetLadder`).
- **Phase 5 — `Custom` Plugin Proof:** Verify a synthetic `ISourceTransportContribution` runs inside Ladder A's un-overridable Tier 1/2 guards with zero `runtime/` or host edits. Document `UpworkSource` hook-in (`TransportTier.Cffi` or `Auto`).
- **Phase 6 — Mechanical `ladder` Verification (`ladder_audit.py` + 6 Properties + Golden Matrix + Mutation + `ParserTests` Gates):**
  1. **`ladder_audit.py` in CI:** Run `python F:\Projects\Agent\skills\insource\Groups\Architecture\ladder\scripts\ladder_audit.py docs/architecture/transport-ladder-rules.json` — must exit `0` (**zero** missing terminal, shadows, severity inversions, unreachable rungs, order-mode violations, impure predicates!).
  2. **Ring 1 (Mock-Free Pure Core):** **Golden Matrix `[Theory]`** (committed table: `facts → (Winner, WinningRuleId, Action)`), **100% rung reachability probe**, **cross-tier conflict tests** (Tier 1 Deny ALWAYS beats Tier 3 Allow/Custom!), **in-tier shuffle determinism**, **mutation checks** (swap/delete rung breaks golden; drop terminal breaks totality loudly!), `AutoTransportLadderPolicy` hysteresis/cooldown/probe-down tests, `HttpFailurePolicy` full matrix.
  3. **Ring 2 (Contract-Verified Fakes + Real SQLite):** `ITransportPluginContractTests` against `FakeTransportPlugin`, `RequestsTransportPlugin`, and `CffiTransportPlugin` (SSRF `TR-007`, HTTPS downgrade block, redirect cap `3`, `8 MiB` `TR-008`, sliced deadline, per-hop `ISourceRequestGate`); `TransportStateSchemaModule` (`PRAGMA foreign_key_check == 0`, restart persistence, inert unknown `source_id`).
  4. **Ring 3 (E2E & API Hostile):** `Requests` hits `cf-mitigated` `403` → escalates to `Cffi` → persists → restart uses `Cffi` → advance `TimeProvider` → probes `Requests` → de-escalates; `MostaqlFetcher` cached WAF token = **1 HTTP call**; `NafezlyFetcher` `RetryAfter.Date`; `TransportsApiModule` BFLA `403`, `Idempotency-Key` `409`, `validateOnly: true` zero-write; `SourceHttpRequestBoundaryTests` & `OrphanFakeGate` green.
  5. **Ring 4 (`ParserTests`):** **`TransportPluginGate`** (every `ISourceModule` declares valid `Transport`; `Custom` has contribution; zero `new HttpClient(`/`new SocketsHttpHandler(` in `sources/*`; zero concrete site/vendor names in `Core/Transport/` or `Infrastructure/Http/`) + **`TransportVendorImportWallGate`** (bans `Loxifi.CurlImpersonate`, `Texnomic.Curl`, `TlsClient`, `Microsoft.Playwright` outside their single declared seam file — planted-fixture proven!). Preserve `WafMintContract`, `TestV4NoSecretsAndNoTokenVocabularyInSharedCode`, `TopologyBoundaryGate`, `TypingTiersGate`, `ErrorHandlingAudit`.
- **Phase 7 — Merge & Verification Commands (PowerShell 5.1):**
  ```powershell
  python "F:\Projects\Agent\skills\insource\Groups\Architecture\ladder\scripts\ladder_audit.py"
  python "F:\Projects\Agent\skills\insource\Groups\Architecture\ladder\scripts\ladder_audit.py" docs/architecture/transport-ladder-rules.json
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
  dotnet run --project apps/desktop/tools/DbMigrationTests -c Debug --no-launch-profile
  dotnet test apps/admin/tests/MostaqlK.Engine.Tests/MostaqlK.Engine.Tests.csproj
  dotnet test apps/admin/tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj
  dotnet test apps/telegram/tests/MostaqlK.Telegram.Tests/MostaqlK.Telegram.Tests.csproj
  ```

---

## 7. Master Execution Checklist
- [ ] **Phase 0:** ADR, `plugin-architecture.md`, `transport-ladder-rules.json`, update `seams`/`error`/`db`/`gates`/`TYPES_CATALOG`.
- [ ] **Phase 1:** `TransportBrands.cs`, `TransportShapes.cs`, `PublicAPI.Unshipped.txt`, `TransportErrors.cs`, pure `TransportLadderDecider` + `AutoTransportLadderPolicy`, upgraded `HttpFailurePolicy`, `ISourceDescriptor.Transport`.
- [ ] **Phase 2:** Bounded `Cffi` Spike (`win-x64` + `linux-x64` 160 MiB Docker RSS + JA3/JA4 echo + trim test); lock winning engine in ADR.
- [ ] **Phase 3:** `TransportPluginRegistry`, `SourceTransportPipeline` (Ladder A + Ladder B, sliced deadline, 10% retry budget, witness metrics), hardened `RequestsTransportPlugin`, `AutoTransportPlugin`, `TransportStateSchemaModule`, `AssetDownloadService` reuse, Desktop/Mobile `ISourceRequestGate`, `apps/admin/Dockerfile` → `11.0`.
- [ ] **Phase 4:** Host `ICffiHttpEngine` adapters, migrate `MostaqlFetcher` (cached token attempt 1!) & `NafezlyFetcher` (`RetryAfter.Date` + CF signal), smart `EnrichmentWorker` retries, `TransportsApiModule`.
- [ ] **Phase 5:** Synthetic `Custom` plugin proof + `UpworkSource` hook-in.
- [ ] **Phase 6:** `ladder_audit.py` exit `0`, Golden Matrix + reachability + cross-tier conflict + shuffle + mutation checks, Ring 2–4 tests, `TransportPluginGate`, `TransportVendorImportWallGate`.
- [ ] **Phase 7:** Full `quality-gate.ps1 -Quick` + clean merge with `feat/ff-scale-fc-matrix` on `canary-all`.
