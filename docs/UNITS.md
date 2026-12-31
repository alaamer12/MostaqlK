# Units

This document is the **router** for the app's unit catalogs — the named,
reusable building
blocks that make up each surface (per
`docs/architecture/cross-platform-architecture.md`).
Each unit has one conventional name used everywhere in the codebase, regardless
of how it's
actually implemented per platform.

The catalog is split per app/surface. Add a new unit's row to the file that
owns the surface
it belongs to, in the same task that introduces it:

| Catalog                                  | Scope                                                                                                                                                                                                                                                                                                                                        |
| ---------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`units/maui.md`](units/maui.md)         | `apps/desktop` + `apps/mobile` MAUI clients (`packages/MostaqlK.Maui.Shared`) — Platform Components, Platform Concepts, Design System, block components & layout barrels, Windows host infrastructure, notifications, tray, startup flags, and the MAUI conventions (adding a unit, event lifetime, Windows constraints, Tajawal typography) |
| [`units/shared.md`](units/shared.md)     | Shared 5-tier libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`) — platform infrastructure, core helpers, settings scopes, source registry & pipeline, diagnostics, notification plumbing, secrets & session cookies                                                                                                           |
| [`units/admin.md`](units/admin.md)       | `apps/admin` Blazor Admin components, pages, and services                                                                                                                                                                                                                                                                                    |
| [`units/telegram.md`](units/telegram.md) | `apps/telegram` headless bot — pure `Core/` policies & wire codecs, `Ports/` contracts, `Application/` use cases, `Infrastructure/` adapters, `Hosting/` loops                                                                                                                                                                               |
| [`units/web.md`](units/web.md)           | `apps/web` Astro design-system units                                                                                                                                                                                                                                                                                                         |

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real
logic in place.

## Flow Control, Mobile Dual-Mode & HTTP Isolation Units (`ADR-0024`)

Cross-surface units introduced by [`architecture/flow-control-architecture.md`](architecture/flow-control-architecture.md) (detailed per-surface entries live in their owning catalogs above):

| Unit | Owning Catalog | Tier / Location | Role | Status |
| --- | --- | --- | --- | --- |
| `FlowExecutionKernel` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Services/FlowControl/FlowExecutionKernel.cs` | Unified host-agnostic 4-stage SEDA execution kernel (`Admission` → `FetchIO` → `ParseTransform` → `CommitSink`) | Planned (`ADR-0024` Phase 3) |
| `FlowCoordinator` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Services/FlowControl/FlowCoordinator.cs` | Process-wide flow-policy coordinator binding `GcraValve`, `HtbCreditPool`, `FrontierScheduler`, `IFlowGovernorPlugin`, and `IAuthorityBus` | Planned (`ADR-0024` Phase 3) |
| `FlowRequestGate` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Services/FlowControl/FlowRequestGate.cs` | Single `ISourceRequestGate` implementation (`AsyncLocal<ReservedFlowPermit?>`) replacing `DescriptorRequestGate` across Admin, Desktop, and Mobile | Planned (`ADR-0024` Phase 3) |
| `SqliteWriteBarrier` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Infrastructure/Database/SqliteWriteBarrier.cs` | Per-DB-path single-writer `SemaphoreSlim(1,1)` + `BEGIN IMMEDIATE` + coalescing commit barrier with single-row fault-isolation replay | Planned (`ADR-0024` Phase 3) |
| `PooledStreamFactory` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs` | Sole `Microsoft.IO.RecyclableMemoryStream` seam (`FLW-W07`) replacing 8 audited raw `new MemoryStream()` hot paths | Planned (`ADR-0024` Phase 3) |
| `InternalApiHttpClientBuilder` | [`units/shared.md`](units/shared.md) | `runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs` | Sole `Microsoft.Extensions.Http.Resilience` (Polly v8) + `Meziantou.Framework.Http.Caching` seam (`FLW-W08`/`FLW-W09`) for internal Platform API and Push dispatch only | Planned (`ADR-0024` Phase 3) |
| `FlowTelemetryStrip` | [`units/admin.md`](units/admin.md) | `apps/admin/src/MostaqlK.Admin/Components/FlowTelemetryStrip.razor` | Compact tabular-nums (`tnum`), WCAG AA Blazor tributary status strip backed by `GET /api/v1/flow/telemetry` (`Q3`) | Planned (`ADR-0024` Phase 4) |
| `IMobileSyncModeCoordinator` | [`units/maui.md`](units/maui.md) | `apps/mobile/Services/Sync/IMobileSyncModeCoordinator.cs` | Orthogonal Mobile Dual-Mode coordinator switching cleanly between `LocalStandalone` and `CloudPush` via `IAuthorityBus` (`Q1`) | Planned (`ADR-0024` Phase 5) |
