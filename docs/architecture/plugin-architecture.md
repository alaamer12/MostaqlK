# Plugin & Transport Architecture

> How MostaqlK seals external capabilities behind project-owned seams and how
> outbound source HTTP traffic flows through the 4-tier transport ladder.
> Binding ADR:
> [`../decisions/transport-tiers-plugin-architecture.md`](../decisions/transport-tiers-plugin-architecture.md)
> · Declarative ladder spec (audited by `ladder_audit.py`):
> [`transport-ladder-rules.json`](transport-ladder-rules.json) ·
> Seam doctrine: [`seams-architecture.md`](seams-architecture.md) ·
> Types: [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md).

---

## 1. The Plugin Premise

A **plugin** is a project-owned contract (`I*`) implemented inside exactly
one designated file or module, registered once at a composition root, and
consumed everywhere else by contract name — never by vendor name. The
**One-File Swap Test**: replacing the implementation may touch exactly one
file plus `Directory.Packages.props` and the DI registration line.

The transport subsystem applies this to outbound HTTP: the engine owns two
fixed guard tiers (security, budget) that **no plugin can override**; source
code selects only *which effective transport tier* it prefers; a `Custom`
plugin can add a bespoke transport but runs inside the same un-overridable
guards.

## 2. Transport Tiers (`TransportTier` vs `EffectiveTransportTier`)

| Tier | Meaning | Plugin |
|---|---|---|
| `Requests` | Managed `HttpClient`/`SocketsHttpHandler` baseline (cost 1) | `RequestsTransportPlugin` (runtime) |
| `Cffi` | Browser-TLS/H2 impersonation engine (cost 3) | `CffiTransportPlugin` → `ICffiHttpEngine` (per-host) |
| `Custom` | Source-bespoke transport via contribution | `ISourceTransportContribution` (inside `sources/*`) |
| `Auto` | Adaptive `Requests`↔`Cffi` escalation with persisted hysteresis | `AutoTransportPlugin` → `AutoTransportLadderPolicy` |

`TransportRequirement(TransportTier Tier, ImpersonationProfile?,
TransportPluginKey?)` is declared per source on `ISourceDescriptor`.
`EffectiveTransportTier` (`Requests|Cffi|Custom`) is what concrete plugins
see — `Auto` is resolved to an effective tier **before** dispatch, so the
compiler proves `Auto` can never reach a plugin.

## 3. The OCP 4-Extension Gate

| Extension | Allowed edit | Forbidden edit |
|---|---|---|
| 1. Add Nth source (`Requests`/`Cffi`/`Auto`) | `TransportRequirement Transport { get; }` on its `ISourceDescriptor` | Pipeline, registry, hosts, other sources |
| 2. Add Nth source with `Custom` transport | One `ISourceTransportContribution` inside `sources/MostaqlK.Sources.<Site>/` | Pipeline, registry, `runtime/`, other sources |
| 3. Swap `Cffi` vendor / sidecar | **1 file** (`ICffiHttpEngine` adapter) + `Directory.Packages.props` | `CffiTransportPlugin`, `AutoTransportPlugin`, `Core/`, `sources/*` |
| 4. Add `ImpersonationProfile` (e.g. `chrome_136`) | 1 allowlist entry + engine profile map row | Pipeline, ladder policy, source fetchers |

## 4. Seams Inventory (transport)

| Capability | Kind | Seam | Public name | Wall | Rule |
|---|---|---|---|---|---|
| Managed HTTP baseline | Framework | `runtime/.../Http/RequestsTransportPlugin.cs` | `ITransportPlugin` | `TransportPluginGate` | `TP-001` |
| Browser TLS/H2 impersonation | Vendor | `apps/admin/.../LoxifiCffiHttpEngine.cs` & `apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs` | `ICffiHttpEngine` | `TransportVendorImportWallGate` | `TW-001` |
| Source bespoke transport | Contract | `apps/admin/.../PlaywrightElharefaBrowserFallback.cs` (`ISourceTransportContribution`, D3) | `ISourceTransportContribution` | `TransportPluginGate` | `TP-002` |
| Adaptive tier state | Utility | `runtime/.../Schema/TransportStateSchemaModule.cs` | `ITransportLadderStateStore` | `RepositoryOwnershipGate` | `RO-001` |
| WAF JS challenge mint | Vendor | `sources/.../MostaqlWafTokenProvider.cs` + `Platforms/*TokenMint.cs` | `ITokenMint` | `WafMintContract` | `WM-001` |

## 5. The Two-Ladder Execution Model

```
call ──▶ Ladder A Tier1 (sec.* deny guards, per redirect hop)
      ──▶ Ladder A Tier2 (budget.* deny guards, per attempt)
      ──▶ Ladder A Tier3 dispatch ──▶ Ladder B (Auto only):
            decide(Facts) → retry_same_rung | mint_and_retry_once |
            escalate_next_tier | probe_requests_once | use_tier | win | exhausted
      ◀── TransportAttemptOutcome(value, TransportAuditTrail)
```

- **`TransportLadderDecider` / `AutoTransportLadderPolicy`** (Capabilities):
  pure `(Facts) → Decision`; zero I/O, zero clocks, zero logs — every rule
  is data audited by `ladder_audit.py`.
- **`SourceTransportPipeline`** (Runtime): the sole `interpret` boundary —
  executes plugins, acquires `ISourceRequestGate` permits per hop, slices
  the deadline budget, enforces the 10% retry budget, persists
  `source_transport_state`, emits witness metrics.
- **`TransportAuditTrail`** rides every outcome: winner, winning rule,
  per-rung `RungWitness` list, budgets spent. Escalations emit
  `transport_escalation_total{source,from,to,reason}` — never a silent
  downgrade.

## 6. Host `ICffiHttpEngine` matrix

Native/browser-TLS engines are sealed per host (see ADR §4): Admin picks
in-process `.so` **or** loopback sidecar (Phase-2 spike decides);
Desktop-Windows P/Invoke; iOS `NSUrlSessionHandler`; Android
`AndroidMessageHandler`; MacCatalyst `NSUrlSessionHandler` or
`UnavailableCffiHttpEngine`. `MostaqlK.Runtime` stays platform-neutral —
**zero RID native packages**.

## 7. Worked example — hooking in `UpworkSource`

Upwork sits behind a bot-sensitive edge, so its module declares an adaptive
or pinned tier on its descriptor — nothing else changes:

```csharp
// sources/MostaqlK.Sources.Upwork/UpworkSource.cs
public TransportRequirement Transport { get; } =
    new(TransportTier.Auto, null, null);   // or TransportTier.Cffi to pin
```

- **`Auto` (recommended):** starts on `Requests` (cost 1); on TLS/WAF/429
  block signals the pure `AutoTransportLadderPolicy` escalates to `Cffi`
  (cost 3), persists `active_tier='cffi'` in `source_transport_state`, and
  probes `Requests` again after the cooldown. De-escalation and probe-down
  are hysteresis-owned — the source never re-arms a blocked tier.
- **`Cffi` (pin):** skips `Auto` resolution entirely; every attempt runs the
  impersonation engine directly. Use when the edge is known to reject the
  managed TLS fingerprint outright.
- **`Custom` (only if bespoke):** the module also ships one
  `ISourceTransportContribution` keyed by a `TransportPluginKey` and returns
  `new TransportRequirement(TransportTier.Custom, null, key)`. The plugin
  still executes inside Ladder A's SSRF/redirect/budget guards — proven by
  `TransportCustomPluginProofTests` (loopback is denied before the plugin
  runs; a `Custom` win produces a normal `TransportAttemptOutcome.Won`).

No pipeline, registry, host, or other-source edit is ever required — that is
the OCP gate in §3, rows 1–2.

---

## 8. Flow Control & Mobile Sync Plugins (`ADR-0024`)

In addition to outbound transport plugins, Flow Control and Mobile Dual-Mode
register three declarative plugin contracts (see
[`flow-control-architecture.md`](flow-control-architecture.md)):

| Plugin Contract | Tier | Built-In Implementations | Runtime Selection Datum |
| --- | --- | --- | --- |
| **`IFlowGovernorPlugin`** (`PluginId`, `Evaluate(GovernorInput) -> AdaptiveDecisionSnapshot`) | `Foundation` (pure) | `DualLoopGradient2AimdGovernor` (default), `StaticClampedGovernor` (active when `ops.flow.adaptive_governor.enabled = false`); extensible to `PidRateGovernor`, `VegasGovernor` | Feature flag `ops.flow.adaptive_governor.enabled` + validated `EffectiveConfigResolver` bounds |
| **`IHostResourceProbePlugin`** (`ReadSnapshot(UtcInstant) -> HostResourcePressureSnapshot`) | `Foundation` (port) / Hosts (impl) | `CgroupMemoryResourceProbe` (Admin Linux cgroup + `GC.GetGCMemoryInfo()` non-cgroup fallback), `DesktopGcResourceProbe` (Desktop), `MobileDeviceHealthProbe` (Android/iOS RAM + battery + LowPowerMode + thermal + metered + `onTrimMemory`), `GcResourceProbe` (Telegram) | Host DI composition root (`AppPlatform`) |
| **`IMobileSyncTransportPlugin`** (`Mode`, `StartAsync`, `StopAsync`, `TriggerSyncAsync`) | `apps/mobile` | `LocalScrapingSyncPlugin` (`MobileSyncMode.LocalStandalone`), `CloudPushSyncPlugin` (`MobileSyncMode.CloudPush`) | `SettingsKeys.MobileSyncMode` gated by `rel.mobile.cloud_push_mode.enabled` |

### Build-Time vs. Runtime Axis

| Axis | Allowed Mechanism | Rationale |
| --- | --- | --- |
| **Executable Code Plugins** (`IFlowGovernorPlugin`, `ISourceModule`, `IHostResourceProbePlugin`, `IMobileSyncTransportPlugin`, `IPushChannelAdapter`) | **Build-time DI registration only** | Mandatory for iOS App Store Guideline 2.5.2 and Google Play policy prohibiting runtime-downloaded executable code; deterministic Native AOT and trimming safety |
| **Policy / Activation Selection** (RPM, concurrency, governor selection, `MobileSyncMode`, `ops.flow.*` kill switches) | **Runtime validated data** via `EffectiveConfigResolver` + `/ff` + `IAuthorityBus` | Live operator tuning and instant kill-switch rollback without redeploying binaries |
