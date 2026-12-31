# Adaptive Flow & Lifecycle Algorithm: design

> Quantitative design and stress-test specification produced using the
> `design-algorithm` reasoning loop (7 phases). Supplements
> [`flow-control-architecture.md`](flow-control-architecture.md) (`ADR-0024`).

---

## 1. Requirements and constraints

- **Purpose and success metric:** Sustain continuous discovery and lifecycle
  re-polling across all monitored freelance sources (`Mostaql`, `Nafezly`,
  `Upwork`, `Elharefa`) inside a **512 MB swapless container** without
  starvation, silent backlog collapse, unbounded SQLite/memory growth, or
  exceeding per-source RPM ceilings.
- **Workload (rates, lifetimes, burst factor):**
  - Mostaql arrivals: **75/day** (low), **125/day** (average), **200/day**
    (peak), **300/day** (stress headroom) — **given** by owner (300/day
    *assumed* stress point).
  - Nafezly / Upwork arrivals: **25–125/day** — **assumed** (sweep range).
  - Active lifecycle window: **14 days** cutoff, **21.5 days** auto-close
    check, **60 days** max settlement age — **given** (`LifecyclePolicy.cs`).
  - Early-exit survival curve (projects closing/completing before day 14):
    **unknown** — tested at **0% early exit** (worst case) and **50% exit
    between days 1–7** (realistic sweep).
  - Diurnal arrival shape: **1.6×** daytime (12 h) / **0.4×** nighttime (12 h)
    — **assumed**.
- **Hard limits and soft targets:**
  - Admin global container budget: **512 MB RAM** swapless (`Soft = 75%`,
    `Hard = 88%`), `HangfireWorkerCount = 1..4` (default `2`),
    `AdminIngestionIoConcurrency = 1..16` (default `8`) — **given**.
  - Mostaql Admin work RPM: **27.0 work RPM** (`28 - 1` reserved discovery),
    **13.5 work RPM** after 1×429 halving — **given** (`AdminRuntimeSettings`).
  - Nafezly / Upwork work RPM ceiling: **5.0 work RPM** (`6 - 1` reserved
    discovery), **2.5 work RPM** after 1×429 — **given** (`NafezlySource.cs`,
    `UpworkSource.cs`).
  - Soft target: steady-state due backlog returns near `0` after outages and
    throttles within hours without starving low-priority lanes.
- **Invariants (must never happen):**
  1. Exceeding a source's hard RPM ceiling or `MinWireSpacing`.
  2. Replaying missed work as debt after an outage (skip-to-now only).
  3. Claiming/releasing DB leases for a source currently backed off or at
     zero work budget.
  4. Unbounded growth of in-memory dictionaries/queues or operational SQLite
     tables over a 90-day+ horizon.
  5. Bypassing `SqliteWriteBarrier` (`BEGIN IMMEDIATE`) on concurrent Admin
     source-state mutations.

## 2. Hypotheses and what the tests said

| # | Hypothesis | Prediction | Test | Result |
| --- | --- | --- | --- | --- |
| H1 | Current `LifecyclePolicy` (2 m Hot, flat `1.75×` cap) survives Mostaql **200/day** sustained peak with 0% early exit | Demand ≤ 27 work RPM normally and recovers cleanly after a 3-day 50% 429 throttle | Per-item walk + 30-day discrete-time sim (seed 42, 2× diurnal, 4 h outage d15, 3-day 50% 429 d20–22) | **partially held / tight margin (computed):** no-pressure worst-case **23.89 RPM** (88% of 27 RPM cap), post-429 at d22 backlog = **175** (vs **13** under Candidate C). |
| H2 | Current `LifecyclePolicy` breaks on **5 work RPM** sources (`Nafezly` / `Upwork`) at **50/day** | Demand exceeds 5.0 work RPM even before any 429 | Per-item walk + 30-day discrete-time sim | **broke (computed):** worst-case demand = **5.97 RPM** (> 5.0 RPM); during 3-day 50% throttle backlog climbs to **430** due items (end of d22) vs **2** under Candidate C. |
| H3 | `IngestionProcessor` claiming leases before checking `IsBackingOff` / `HasWorkBudget` wastes write transactions and starves healthy siblings | Backed-off source enters claim→release loop on every pass | Static code audit of `IngestionProcessor.cs` | **broke (audit):** `ClaimNextAsync` ran before `IsBackingOff` / `HasWorkBudget` checks. |
| H4 | Operational SQLite tables (`telemetry_events`, `job_runs`, `ingestion_outbox`, completed settled `admin_work_items`) accumulate without bound | Zero `DELETE FROM` retention queries exist | Repo grep across `apps/admin/src/MostaqlK.Admin/` | **broke (audit):** `0` pruning queries existed. At 90 days this drives steady DB/WAL growth. |
| H5 | `SourcePipelineStatus._queueEnqueuedAt` grows without bound if items are dropped or abandoned | Unlike `_projectTitles` (capped at 512), `_queueEnqueuedAt` has no cap | Static code audit of `SourcePipelineStatus.cs` | **broke (audit):** `_queueEnqueuedAt` had no size bound, pinning memory and `OldestQueuedItemSeconds`. |
| H6 | `ReserveDiscoveryAsync` / `ReleaseDiscoveryAsync` bypass `SqliteWriteBarrier` | Raw `OpenConnection()` writes race with coalesced `BEGIN IMMEDIATE` writers | Static code audit of `AdminIngestionStore.cs` | **broke (audit):** both methods opened raw connections directly instead of routing through `_writeBarrier.ExecuteImmediateAsync`. |

*Note on model omissions:* The 30-day Python simulation used deterministic
1-minute ticks, zero HTTP retry amplification, and assumed exact RPM
availability (no variable TLS/WAF latency). Real-world latency and 429
storms tighten margins further — which is why budget scaling + continuous
`6×` elastic stretch are essential.

## 3. Candidates considered

| Candidate | Core idea | Verdict | Why |
| --- | --- | --- | --- |
| **A — Current** | Fixed 2 m Hot → 53.3 m Warm → 720 m Cold, step pressure `1.0 / 1.35 / 1.75×` | Rejected | Exceeds 5 RPM on Nafezly/Upwork at 50/day (**5.97 RPM**); leaves **175** (Mostaql) and **430** (Nafezly) overdue items after a 3-day 50% throttle. |
| **B — Continuous 6× Elastic** | Keep 2 m Hot baseline when idle, replace step pressure with smooth `1.0–6.0×` backlog-scaled stretch | Runner-up | Fixes throttle spikes (**24** Mostaql / **22** Nafezly at d22), but still fires 172 requests/item on 5 RPM sources when idle. |
| **C — Budget-Aware Curve + Continuous 6× Elastic** | Scale Hot/Warm start/end upward when `workRpm < 20` (up to `2.5×`, capped at 15 m / 180 m), plus continuous `1.0–6.0×` elastic stretch scaled to `targetDue = max(5, workRpm * 2)` | **Chosen** | Meets all invariants across both 27 RPM and 5 RPM sources; cuts Nafezly 50/day worst-case demand to **3.33 RPM** (33% headroom vs 5.97 RPM overload), slashes d22 post-throttle backlog to **13** (Mostaql) / **2** (Nafezly), and pulls Mostaql 300/day stress down to **9.79 RPM** at `6×` stretch. |

## 4. Chosen design

1. **Budget-aware curve + continuous 6× elastic stretch (`LifecyclePolicy.Compute`)** — removes H1 tight margin and H2 5 RPM overload; guarantees smooth proportional degradation up to `6.0×` within `[effectiveHotStart, 720]` minutes; costs slightly slower Hot checks (`~5 m` instead of `2 m`) on tight `≤ 5 RPM` sources only.
2. **Lease-or-Yield pre-check (`IngestionProcessor.ProcessOneAsync`)** — removes H3 claim-then-release churn; guarantees backed-off or zero-budget sources consume zero DB write leases; costs one in-memory property check per loop iteration.
3. **Periodic SQLite retention pruning (`AdminIngestionStore.PruneRetentionAsync`, called by `AnalyticsJobs.MaintainDatabaseAsync`)** — removes H4 unbounded 90-day accumulation; guarantees bounded windows (**14 d** `telemetry_events` & processed `ingestion_outbox`, **30 d** finished `job_runs` & settled completed `admin_work_items`); costs one batched `BEGIN IMMEDIATE` maintenance pass per maintenance run.
4. **Bounded queue-age map (`SourcePipelineStatus._queueEnqueuedAt`)** — removes H5 slow leak; guarantees at most **1,024** tracked entries (`MaxTrackedQueuedItems`), evicting oldest timestamps first; costs O(n log n) only when count exceeds 1,024.
5. **Discovery lease write-barrier routing (`ReserveDiscoveryAsync` / `ReleaseDiscoveryAsync`)** — removes H6 `SQLITE_BUSY` upgrade/contention races; guarantees single-writer serialization via `_writeBarrier.ExecuteImmediateAsync`; costs negligible lock queuing (sub-millisecond SQLite updates).

Parameters and derivations:

| Parameter | Value | Derivation |
| --- | --- | --- |
| `effectiveHotStart` (when `effectiveWorkRpm < 20`) | `min(15, minInterval * min(20 / workRpm, 2.5))` | Derived from Candidate C sweep (5 RPM → 5.0 m) |
| `effectiveWarmEnd` (when `effectiveWorkRpm < 20`) | `min(180, WarmEndMinutes * min(20 / workRpm, 2.5))` | Derived from Candidate C sweep (5 RPM → 133.3 m) |
| `targetDue` | `max(5, workRpm * 2)` | 2 minutes of work budget buffer before elastic stretching |
| `pressure` | `clamp(1 + max(0, (due - 0.5 * targetDue) / targetDue), 1.0, 6.0)` | Smooth proportional stretch; replaces flat `1.75×` cliff |
| `telemetry_events` / processed `ingestion_outbox` TTL | `14 days` | Operational safety margin beyond weekly debugging window |
| `job_runs` / settled `admin_work_items` TTL | `30 days` | Monthly audit trail without unbounded growth |
| `MaxTrackedQueuedItems` | `1,024` | 2× `MaxRememberedTitles` (512), bounded ~100 KB heap |

## 5. Verified behaviour of the combined design

All figures below are **computed** by [`tools/flow_algorithm_sim.py`](../../tools/flow_algorithm_sim.py) (`seed=42`,
skip-to-now scheduling, relative-lateness ordering matching
`AdminIngestionStore.EnqueueDueLifecycleBatchAsync`):

| Scenario | Current (A) | Chosen (C) | Budget | Margin (C) |
| --- | --- | --- | --- | --- |
| Mostaql 75/day realistic (5 d exit) | 7.03 RPM | **7.03 RPM** (**2.45** @ 6×) | 27.0 RPM | **+19.97 RPM (74% free)** |
| Mostaql 125/day realistic (5 d exit) | 11.72 RPM | **11.72 RPM** (**4.08** @ 6×) | 27.0 RPM | **+15.28 RPM (57% free)** |
| Mostaql 200/day worst-case (0% exit) | 23.89 RPM | **23.89 RPM** (**6.53** @ 6×) | 27.0 RPM | **+3.11 RPM (12% free)** |
| Mostaql 200/day + 4 h outage + 3 d 50% 429 (d22 end due) | 175 due | **13 due** | catch-up → 0 | **13.5× smaller backlog** |
| Mostaql 300/day stress (0% exit, no pressure) | 35.83 RPM | **35.83 RPM** (**9.79** @ 6×) | 27.0 RPM | Elastic absorbs spike |
| Nafezly 50/day worst-case (0% exit) | 5.97 RPM (over) | **3.33 RPM** (**1.25** @ 6×) | 5.0 RPM | **+1.67 RPM (33% free)** |
| Nafezly 50/day + 4 h outage + 3 d 50% 429 (d22 end due) | 430 due | **2 due** | catch-up → 0 | **215× smaller backlog** |
| Nafezly 80/day worst-case (0% exit) | 9.56 RPM (over) | **5.33 RPM** (**2.00** @ 6×) | 5.0 RPM | Elastic holds below 5 RPM |

**90-day SQLite row projection (derived, 200 projects/day):**

| Table | Unbounded (90 d) | Bounded by `PruneRetentionAsync` | TTL |
| --- | --- | --- | --- |
| `telemetry_events` | `288,000` | **`44,800`** | 14 d |
| `job_runs` | `43,200` | **`14,400`** | 30 d |
| `ingestion_outbox` | `162,000` | **`25,200`** | 14 d |
| `admin_work_items` | `36,000` | **`12,000`** | 30 d |

*Long-horizon note:* Queue depth stays bounded across days 15, 22, and 30
(no upward secular drift). SQLite operational tables are bounded by
`PruneRetentionAsync` (14 d / 30 d TTLs). In-memory `_queueEnqueuedAt` is
hard-capped at 1,024 entries.

## 6. Guarantees and non-guarantees

- **Guaranteed:**
  - Zero lease claim/release churn for backed-off or zero-budget sources.
  - Intervals always stay bounded inside `[effectiveHotStart, 720]` minutes.
  - `ReserveDiscoveryAsync` / `ReleaseDiscoveryAsync` serialize through
    `SqliteWriteBarrier` (`BEGIN IMMEDIATE`).
  - `_queueEnqueuedAt` never exceeds `1,024` entries.
  - Retention pruning never deletes active (`tracking_state != 'Settled'`)
    work items or unprocessed (`processed_at IS NULL`) outbox rows.
- **Not guaranteed:**
  - Maintaining Hot freshness (`< 10 m`) if arrivals stay at **300+/day** on
    a 27 RPM cap with 0% early exit — elastic stretch degrades freshness
    deliberately instead of dropping items or exceeding the RPM ceiling.
  - Exact prediction of real early-exit survival rates until live telemetry
    measures them.

## 7. Telemetry and tripwires

| Signal | Normal | Alert when | Implies |
| --- | --- | --- | --- |
| Due backlog (`GetDueLifecycleCountAsync`) | `< 2 × workRpm` | `> 4 × workRpm` sustained > 6 h | Real arrivals or survival curve exceeded assumed bounds; elastic stretch is actively sacrificing freshness |
| Effective pressure multiplier | `1.0–1.5×` | `≥ 4.0×` sustained > 24 h | Budget exhausted or prolonged upstream 429 throttle |
| SQLite operational table row counts | Bounded by 14 d / 30 d arrivals | Growing week-over-week after maintenance | `MaintainDatabaseAsync` / `PruneRetentionAsync` not running or failing |
| Container RSS / GC heap (512 MB cap) | `< 75%` (`< 384 MB`) | `≥ 75%` sustained or `≥ 88%` (`Hard`) | Memory pressure / slow leak outside bounded pools |
| `OldestQueuedItemSeconds` | `< 600 s` | `> 3,600 s` with active workers | Worker stall, blocked source, or evicted abandoned items |

## 8. Open assumptions and next checks

- **Real Mostaql / Nafezly early-exit survival curve (assumed 0%–50%):**
  confirm cheaply after 14 days of live ingestion by querying
  `tracking_state` transition age percentiles in `admin_project_state`.
- **Actual Nafezly / Upwork / Elharefa daily arrival rates (assumed 25–125/day):**
  measure from `admin_project_state` `GROUP BY source_id, date(first_observed_at_utc)`.
- **Actual 429 cooldown duration and frequency:** measure from
  `telemetry_events` (`event_type = 'enrichment_http'`, `severity = 'warn'`).

## 9. Operating notes

- **Adjustable without a deploy:** `SteadyMaxRpm`, `P2HotMinutes`,
  `ActiveCutoffDays`, `AutoCloseCheckDays`, `PostCloseAuditDays`, and
  `JitterPercent` via `AdminRuntimeSettings`.
- **Safe fallback:** omitting `effectiveWorkRpm` in `LifecyclePolicy.Compute`
  preserves legacy `1.0 / 1.35 / 1.75×` step behavior for isolated unit tests.
  Retention pruning runs inside the existing `mostaqlk-admin-database-maintenance`
  Hangfire job and never drops active rows or user data.

## 10. Executable Reference Model

The quantitative model that produced every computed figure in Section 5 is
committed at [`tools/flow_algorithm_sim.py`](../../tools/flow_algorithm_sim.py)
(Python standard library only, zero external dependencies).

```bash
python tools/flow_algorithm_sim.py
python tools/flow_algorithm_sim.py --days 90 --mostaql-rates 75,125,200,300
python tools/flow_algorithm_sim.py --seed 7 --outage-hours 6 --throttle-days 4
```

**Maintenance rule for future agents:** before changing lifecycle curves in
`LifecyclePolicy.cs`, RPM/credit envelopes in `SurfaceFlowEnvelope.cs`, or
retention TTLs in `AdminIngestionStore.PruneRetentionAsync`, re-run
`python tools/flow_algorithm_sim.py` and update Section 5 above with the new
computed numbers.
