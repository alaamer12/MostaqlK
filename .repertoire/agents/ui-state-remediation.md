# UI State Remediation (Blazor Admin)

- **Role:** implementation agent for the four user-visible correctness defects (F1–F4) plus two small local items (L1, L2) identified by `.repertoire/agents/ui-states-resource-auditor.md`.
- **Worktree:** `D:\.Private\MostaqlK-Canary-Blazor` (branch `feat/blazor-mostaql-scraper`), .NET 10 Blazor Server Admin.
- **Skill used:** `implement` (Gate 1 brief, Gate 2 toolchain detection, Gate 3 docs grounding) — see "Grounding" below.
- **Mode:** only the files in the ownership list were edited; nothing committed, nothing pushed, no E2E / quality-gate / host run.

## Gate 1 — coding brief

```
scope      : src/MostaqlK.Admin Blazor Admin (AdminShell, AdminRoutes, DashboardPage,
             AdminQueryStatus, AdminLoadingState, AdminInterop, admin-interop.js, app.css)
stack      : C# / .NET 10, ASP.NET Core Blazor Web App (Interactive Server + prerender),
             MudBlazor 9.14, Blazor-ApexCharts 8.0, bunit 2.15.2, xunit 2.9.3
touches    : interfaces (IJSRuntime bridge, [JSInvokable]), navigation/lifecycle (prerender,
             render cascade), a11y (role=status, sr-announcer, aria-busy), errors (export and
             URL-rewrite failure contracts), persistence (none), styling (banner CSS),
             concurrency (circuit disconnect, listener teardown)
docs need  : prerender + OnAfterRender semantics -> Blazor component lifecycle docs;
             parent->child re-render rules -> Blazor component rendering docs;
             circuit/connection state from JS -> Blazor SignalR guidance (.NET 10)
```

## Gate 2 — toolchain

`MostaqlK.Web.slnx` + `src/MostaqlK.Admin/MostaqlK.Admin.csproj` (`net10.0`, `Nullable enable`,
`EnforceCodeStyleInBuild`), `tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj`
(bunit 2.15.2). No JS manifests involved, no dependency added, no install run. Verified locally
that `Microsoft.AspNetCore.App 10.0.15` ships `blazor.web.js` (inspected a published copy under
`.repertoire/progress/admin-e2e-publish-*/wwwroot/_framework/blazor.web.js`) for the exact
`.NET 10` event/handler names.

## Fixes

### F1 — prerender no longer fakes a failure — DONE

`DashboardPage.razor`

- New state: `_interactive`, `_pendingUrl`.
- `UpdateUrlAsync` now computes the canonical URL, and when the component is not yet
  interactive it only records the intent (`_pendingUrl`) — no `await JS.ReplaceUrlAsync` inside
  the query path, so `LoadAsync`'s `catch (Exception)` can no longer paint the red
  "failed unexpectedly" bar over valid data.
- `OnAfterRenderAsync(firstRender: true)` flips `_interactive` and flushes the recorded URL.
  `OnAfterRender`/`OnAfterRenderAsync` are documented as never running during prerender/static
  SSR, which is what makes the flush safe.
- The best-effort rewrite moved to `ReplaceUrlAsync`, which narrows the swallow to
  `JSException`, `TaskCanceledException` and `InvalidOperationException` (the host-side static
  rendering / `JSDisconnectedException` shapes). An address-bar cosmetic never outranks loaded
  data.
- `AdminRoutes.razor` left unchanged (prerender stays on).

Test: `ComponentTests.DeepLinkUrlEnhancementFailureKeepsTheLoadedDataVisible` — renders
`/admin/overview?source=all` (canonical URL differs, so the rewrite is attempted) with a fake
`IJSRuntime` that fails `adminInterop.replaceUrl` with `InvalidOperationException`; asserts the
metrics render, that the rewrite was attempted, and that no `inline-notice error` /
"failed unexpectedly" / "could not be loaded" markup appears.

### F2 — circuit disconnect detected and shown — DONE

`AdminShell.razor`, `admin-interop.js`, `app.css`

- Banner is now .NET state driven: `hidden="@ConnectionBannerHidden"`,
  `ConnectionBannerText` ("Connection to the server was lost. The values on screen are from the
  last successful read. …"), a Reload button (`data-connection-reload="true"`), `role="status"`,
  and the same text pushed into `#sr-announcer` via `_announcement`.
- New `[JSInvokable] ReportConnectionState(string state)` normalises to
  `connected` / `reconnecting` / `disconnected`, ignores no-op repeats, and re-renders.
- `initializeConnectionStatus(dotNet)` now hooks the real Blazor Web App connection lifecycle:
  the documented .NET 10 `components-reconnect-state-changed` event
  (`event.detail.state` → `show`/`retrying`/`paused` = reconnecting, `hide` = connected,
  `failed`/`rejected` = disconnected) on the `#components-reconnect-modal` element, plus the
  existing `navigator.onLine` online/offline fast path, all reported to .NET.
- `AdminShell` renders a hidden `<div id="components-reconnect-modal">`. Two reasons: the state
  event is only dispatched on that element, and its presence keeps Blazor from building its own
  fallback reconnect overlay, so the app banner stays the single source of truth
  (`#components-reconnect-modal { display: none; }` in `app.css`).
- Reload is handled in JS (`location.reload()` through a delegated click listener on the banner)
  because a dead circuit cannot service an `@onclick`.
- `Blazor.start()` / `autostart="false"` was deliberately NOT used: a custom
  `circuit.reconnectionHandler` requires editing `App.razor` (outside ownership) and replaces
  the built-in retry process; the documented DOM event gives the same signal non-invasively.
- Mobile-drawer behavior and its tests are untouched (`.admin-shell` markup unchanged apart from
  the banner/modal nodes).

Tests: `UiDisplayTests.CircuitLossAnnouncesTheStaleDataBannerWithAReloadAction` (banner hidden
while connected, visible with "last successful read" + Reload + `role=status` + announcer text on
`reconnecting`, hidden again on `connected`) and
`UiDisplayTests.ConnectionInteropTracksTheBlazorCircuitAndReleasesItsListeners` (script-level
assertion of the modal lookup, add/remove of the state event, `ReportConnectionState` call,
listener removal).

### F3 — staleness is live — DONE

`AdminQueryStatus.razor`, `AdminShell.razor`

- `IsStale` = `AdminPageCatalog.IsStale(Envelope) || IsAged`, with
  `IsAged => ShellTickUtc is { } tick && tick - Envelope.AsOfUtc > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes)`.
  `AnalyticsLimits.StaleProjectionMinutes` (15) is the threshold used by the age check;
  `AsOfUtc` is the service's `status.LastSuccessUtc`, so the age is measured against the read
  the values came from. No new timer.
- Re-evaluation rides the shell's existing 15-second status poll: `LoadPipelineStatusAsync`
  stamps `_statusTickUtc = TimeProvider.GetUtcNow()` before `StateHasChanged`, and `<main>` now
  wraps `@PageContent` in `<CascadingValue Value="_statusTickUtc">` (`DateTimeOffset?`). A
  changed cascading value re-renders consumers directly, which is why the notice flips without
  depending on parameter-equality subtleties in the render cascade; `AdminShell` gains
  `[Inject] TimeProvider` (already a registered singleton — `Program.cs:124`).
- `TimeProvider` is injected in the shell, not in `AdminQueryStatus`: several component tests
  (`PopulatedDashboardComponentTests`) build their own providers without it, and unregistered
  injected services throw at render. A page rendered outside the shell keeps the previous
  fetch-time behavior instead of inventing an "infinitely old" read.
- `AdminPageCatalog.cs` was not touched (outside ownership); see follow-ups — its own lag
  comparison still hard-codes `TimeSpan.FromMinutes(15)` instead of the constant.

Test: `UiDisplayTests.ShellStatusTickReAgesTheEnvelopeAndSurfacesStaleness` — renders the real
`AdminShell` around an `AdminQueryStatus` with a fresh "ok" envelope, asserts no stale notice,
advances a `MutableTimeProvider` past `StaleProjectionMinutes`, drives the shell's existing
status-load path, and asserts "Stale projection" becomes visible with no manual data refresh.

### F4 — export tells the truth — DONE

`DashboardPage.razor`, `AdminInterop.cs`, `admin-interop.js`

- `downloadExport(url)` fetches with `credentials: 'same-origin'`; on non-OK it returns
  `{ ok: false, statusCode, title }` where `title` is the `application/problem+json` title the
  export endpoints actually emit (`Results.Problem(title: "Analytics request failed", …)` in
  `Api/DashboardEndpoints.cs:262-279`, i.e. 400/401/403/413/429/503/500 are now visible), and on
  OK it turns the response into a blob + anchor download, preserving the server
  `Content-Disposition` filename (`filename*=UTF-8''…` / `filename="…"`), so the bounded CSV and
  Parquet exports still land as files.
- `AdminInterop.DownloadExportAsync` (returns `AdminExportDownload(bool Ok, int StatusCode,
  string? Title)`); the old fire-and-forget `DownloadUrlAsync` bridge is gone (its only caller
  was this page; `downloadUrl` stays in JS as the anchor helper used by `downloadExport`).
- `ExportAsync` shows the real outcome: success → "Export complete. The file is in the browser
  downloads."; failure → inline `_exportError`
  "The export failed with status 401. Analytics request failed. Retry the export." + error toast;
  a null/absent result falls back to the browser-could-not-complete message. No API handler file
  was changed.

Test: `ComponentTests.ExportFailureIsReportedInsteadOfASuccessToast` — a 401 problem-details
result from the JS mock must surface the status and title inline, keep the data visible, and
must not produce any success wording.

### L1 — drawer/connection listener disposal — DONE

`admin-interop.js` already had `disposeDrawer`; `AdminInterop.DisposeDrawerAsync` /
`DisposeConnectionStatusAsync` now expose both, and `AdminShell.Dispose` releases them through
`ReleaseBrowserListenersAsync` (fire-and-forget, matching the file's existing `_ = Task()` style,
with `JSException` / `TaskCanceledException` / `InvalidOperationException` — which also covers
`JSDisconnectedException` — caught because disposal races the circuit). `disposeConnectionStatus`
removes the online/offline, banner-click and reconnect-state listeners, so the per-circuit
listener leak flagged in the audit closes. `_drawerDotNetRef` became `_shellDotNetRef` (one
reference now serves drawer + connection callbacks).

### L2 — aria-busy during background refresh — DONE

`DashboardPage.razor`: `<div class="page-surface" aria-busy="@(_loading && _envelope is not null
? "true" : null)">` — set only while old data stays on screen during a reload; the initial
skeleton keeps its own `role="status"`.

## Files touched

| File | Change |
|---|---|
| `src/MostaqlK.Admin/Components/DashboardPage.razor` | F1 deferred URL flush + `ReplaceUrlAsync`; F4 honest export; L2 `aria-busy` |
| `src/MostaqlK.Admin/Components/AdminShell.razor` | F2 banner state + `ReportConnectionState` + reconnect-modal node + `TimeProvider` tick; F3 cascading `_statusTickUtc`; L1 disposal |
| `src/MostaqlK.Admin/Components/AdminQueryStatus.razor` | F3 age-based `IsStale` via `AnalyticsLimits.StaleProjectionMinutes` |
| `src/MostaqlK.Admin/Components/AdminInterop.cs` | `DownloadExportAsync` + `AdminExportDownload`, `DisposeDrawerAsync`, `DisposeConnectionStatusAsync`, `InitializeConnectionStatusAsync(dotNet)`; dropped `DownloadUrlAsync` |
| `src/MostaqlK.Admin/wwwroot/admin-interop.js` | `downloadExport`, circuit-lifecycle + network listeners, `disposeConnectionStatus`, `downloadUrl(url, fileName)` |
| `src/MostaqlK.Admin/wwwroot/css/app.css` | banner flex layout, `#components-reconnect-modal { display: none; }` |
| `tests/MostaqlK.Admin.Tests/ComponentTests.cs` | F1 + F4 tests, `FakeAdminInterop`, `CreateContext(js:)` |
| `tests/MostaqlK.Admin.Tests/UiDisplayTests.cs` | F3 + F2 + JS-script tests, shell harness helpers, `TimeProvider` registration for the shell tests |

`AdminRoutes.razor` and `AdminLoadingState.razor` needed no change for these fixes (left
untouched).

## Verification

Command (only the Admin unit project, never in parallel with a build, no E2E, no
`tools/quality-gate.ps1`, no host start):

```
dotnet test tests/MostaqlK.Admin.Tests/MostaqlK.Admin.Tests.csproj -c Debug --nologo
```

- Final full run: **Failed 6, Passed 229, Total 235** (5 m 07 s).
- Focused re-runs: `MostaqlK.Admin.Tests.ComponentTests` → 22/22 passed;
  `MostaqlK.Admin.Tests.UiDisplayTests` → 13/13 passed;
  `IngestionTests.ShutdownStopsAcceptingWork` → 1/1 passed in isolation.
- Remaining failures, all outside the touched surface:
  - `PopulatedDashboardComponentTests` × 5 (pre-existing): the test asserts
    `.query-status .status-badge == "ok"` (and, in the non-rendering catalog case,
    `status == "ok"` in `tests/Fixtures/populated-dashboard.json`), while the fixture honestly
    carries `partial` for overview/lifecycle/scoring and `unavailable` for freelancers — matching
    `Services/DashboardQueryService.cs:87-96`. Nothing in this remediation sets or labels that
    status, and the catalog case renders no component at all.
  - `IngestionTests.ShutdownStopsAcceptingWork` × 1 (flaky under the current machine load;
    ingestion lifecycle code, passes in isolation).

## Grounding (sources consulted, not memory)

- `OnAfterRender`/`OnAfterRenderAsync` "aren't invoked during prerendering or static
  server-side rendering… because those processes aren't attached to a live browser DOM" —
  ASP.NET Core Razor component lifecycle (.NET 10 moniker). Basis for the F1 flush point.
- Blazor component rendering: components "skip rerenders due to parameter updates" when all
  parameters are known types that haven't changed — reason F3 uses a changing cascading value
  instead of trusting the parent re-render cascade.
- ASP.NET Core Blazor SignalR guidance (.NET 10): the `components-reconnect-*` CSS classes and
  the `components-reconnect-state-changed` event on the `#components-reconnect-modal` element,
  with `show`/`paused`/`hide`/`retrying`/`failed`/`rejected` states and
  `event.detail.state`; also `Blazor.start({ circuit: { reconnectionHandler: { onConnectionDown,
  onConnectionUp } } })` requiring `autostart="false"`. Cross-checked against the shipped
  `blazor.web.js` (`ReconnectStateChangedEventName = "components-reconnect-state-changed"`,
  dialog lookup by `dialogId`, states `show/update/hide/failed/rejected/paused/retrying`).
- `Api/DashboardEndpoints.cs` (`Problem`, `PreparedExportResult`) for the export failure shape and
  `Content-Disposition` filename; `Analytics/AnalyticsLimits.cs:19` for the constant name.

## Follow-ups needed outside this agent's file ownership

1. **`docs/UNITS.md`** (Blazor Admin units, l.482/483): the `AdminInterop` row should now read
   "fetch-verified export download, URL replacement, drawer focus/inert/Escape plus drawer and
   connection-listener teardown, circuit state reporting"; the `AdminShell` row should mention the
   status tick that re-ages staleness, and `DashboardPage` should say the URL rewrite is deferred
   to the first interactive render. No new unit was introduced, so no new row is required.
2. **`src/MostaqlK.Admin/Components/AdminPageCatalog.cs`** (l.141): `IsStale` still compares
   `envelope.ProjectionLag > TimeSpan.FromMinutes(15)`; replace the literal with
   `AnalyticsLimits.StaleProjectionMinutes` so the threshold truly has one source.
3. **`tests/MostaqlK.Admin.Tests/PopulatedDashboardComponentTests.cs` + `tests/Fixtures/…json`**:
   stale expectations (assert `ok` where the service honestly reports `partial` /
   `unavailable`); this is the pre-existing 5-failure set, unrelated to these fixes.
4. **`src/MostaqlK.Admin/App.razor`**: still has no `#blazor-error-ui` block (audit §6 finding 2).
   Not needed for F1–F4, and no `autostart="false"` was introduced on purpose.
5. **`tests/MostaqlK.E2E/AdminBrowserTests.cs`**: worth adding a fault scenario (kill the circuit
   / 401 export) now that both paths are observable from .NET; the E2E suite was not run here.
6. Path note: the interop script is `src/MostaqlK.Admin/wwwroot/admin-interop.js` (referenced as
   `<script src="admin-interop.js">` in `AdminRoutes.razor:6`), not `wwwroot/js/admin-interop.js`
   as listed in the assignment; that is the file edited.
