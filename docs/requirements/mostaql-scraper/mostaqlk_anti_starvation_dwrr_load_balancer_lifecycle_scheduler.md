# MostaqlK Admin — Anti-Starvation DWRR Load Balancer & Lifecycle Scheduler Specification

> **Purpose:** Engineering specification for scheduling continuous discovery and lifecycle tracking of Mostaql projects at steady-state scale without triggering HTTP rate-limit cliffs, starving aging queues, or accumulating unbounded ghost-project debt over months of continuous operation.

---

## 1. Platform Discoveries & Real-World Constraints

Designing an accurate scraper and analytics engine requires matching the scheduler directly to Mostaql's empirical traffic profile and platform rules rather than generic marketplace assumptions.

### A. Traffic & Rate-Limit Envelope
* **Daily Inflow Rate:** $\lambda \approx 120$ newly published projects per day ($\approx 5$ projects/hour average, spiking to $12\text{–}15$ projects/hour during Gulf/MENA business peaks).
* **Early Conversion Velocity:** Roughly $20\%$ of projects are awarded within the first 24 hours (Same-Day Award Rate).
* **Rate-Limit Cliff:** Concurrent or burst traffic hits Mostaql's rate limiter at approximately $220$ requests. Sustained pacing must stay far below this burst threshold with strict concurrency and inter-request spacing controls.

### B. Mostaql Lifecycle Rules (Critical Platform Boundaries)
1. **21-Day Open Bidding Window (Not 14 or 15 Days):** A published project remains `Open` for exactly **21 days** ($504\text{h}$), after which Mostaql automatically flips its status to `Closed` (`مغلق`). Projects surviving past Day 14 are overwhelmingly dead-ends.
2. **Early Manual Closure:** A client may manually close a project before Day 21 to stop new bids, review existing proposals, or cancel.
3. **45-Day Latent Post-Close Hiring Window:** Even after a project closes (manually or automatically at Day 21), the client can continue messaging existing bidders and accept a previously submitted offer for up to **45 days** ($1080\text{h}$) from publication.
4. **Project Reopening:** A client can reopen a closed or cancelled project at any time, returning it to the live `Open` feed.
5. **3-Closed-Projects Cap:** Clients are capped at **3 closed projects within 30 days** (manual or auto-closed), which acts as a strong behavioral signal for identifying non-hiring window shoppers.
6. **Private Accepted Bids & Post-Award Edits:** Winning bid amounts are not publicly disclosed, and an awarded contract's price/duration can be modified up to 6 times during execution—meaning economic rollups must be explicitly labeled as **Estimated GMV (Budget Midpoint)**.

---

## 2. Steady-State Mathematical Proof & Starvation Diagnosis

### A. Why Naive Schedulers Collapse by Month 1–12
By **Little's Law**, the steady-state number of active tracked items is:

$$L = \lambda \cdot W$$

where $\lambda = 120\text{ projects/day}$ and $W$ is the average tracking lifespan in days.

If roughly $40\%$ of projects ($\approx 48/\text{day}$) are ghost projects that never formally close and the scheduler keeps polling them at $2\text{ req/day}$ **without a hard retirement cutoff**, active load diverges linearly forever:

| Elapsed Time | Accumulated Ghost Projects | Extra Ghost Polling Load | System Outcome |
| :--- | :---: | :---: | :--- |
| **Day 14** | $672$ | $+0.93\text{ RPM}$ | Appears healthy |
| **Day 30** | $1,440$ | $+2.00\text{ RPM}$ | Noticeable Cold-lane lag |
| **Day 180** | $8,640$ | $+12.00\text{ RPM}$ | Severe backlog; rate-limit contention |
| **Day 365** | $17,520$ | $+24.33\text{ RPM}$ | **Guaranteed starvation & collapse** |

### B. Smooth Age-Based Decay Curve
To capture high-resolution early bid velocity (starting at $2\text{ min}$ right after publication) while tapering gracefully to $2\text{ req/day}$ ($720\text{ min}$) by Day 14 ($336\text{h}$), we define the smooth linear-age decay function:

$$I(\text{age}_h) = \min\!\left(720,\; 2 + \frac{718}{336} \cdot \text{age}_h\right) \text{ minutes}$$

Key milestones along this curve:
* $\text{age} = 0\text{h} \rightarrow 2\text{ min}$ (captures Golden Window & initial bid bursts)
* $\text{age} = 1\text{h} \rightarrow 4.1\text{ min}$
* $\text{age} = 6\text{h} \rightarrow 14.8\text{ min}$
* $\text{age} = 24\text{h} \rightarrow 53.3\text{ min}$
* $\text{age} = 7\text{d}\; (168\text{h}) \rightarrow 361\text{ min}\; (\approx 6\text{h})$
* $\text{age} = 14\text{d}\; (336\text{h}) \rightarrow 720\text{ min}\; (12\text{h} = 2\text{ req/day})$

### C. Steady-State Load Budget ($\lambda = 120\text{ projects/day}$)
Integrating requests over a project's full lifecycle (including **P1 Discovery** at $1.0\text{ RPM}$ and initial detail enrichment at $0.08\text{ RPM}$):

| Tail Strategy (Days 14–21+) | Max Reqs / Project | Realistic Expected Reqs / Project | Steady-State Total RPM | Worst-Case RPM ($0\%$ Close) |
| :--- | :---: | :---: | :---: | :---: |
| Naive $2\text{ req/day}$ through Day 21 | $182$ | $126.6$ | $11.63\text{ RPM}$ | $16.25\text{ RPM}$ |
| **Zero-Waste Dormant Tail ($14\text{d} \rightarrow 21.5\text{d}$)** | **$170$** | **$124.5$** | **$11.45\text{ RPM}$** | **$15.25\text{ RPM}$** |
| **Dormant Tail + 1-Shot Day 45.5 Audit** | **$171$** | **$124.7$** | **$11.47\text{ RPM}$** | **$15.33\text{ RPM}$** |

**Proof of Stability:** Parking dead-end projects past Day 14 in the **Dormant Tail** adds only $+0.03\text{ RPM}$ ($\approx 142$ parked projects, $\approx 22$ final verification calls/day). With a steady-state ceiling of **$28\text{ RPM}$** (and $4$ concurrent workers), the system operates with **$2.4\times$ headroom** over normal load and **$1.8\times$ headroom** over the theoretical worst case—while staying an order of magnitude below Mostaql's $\approx 220$ burst cliff.

---

## 3. The 4-Part Anti-Starvation Architecture

Solving macro accumulation is only half the battle; a peak traffic surge or recovery after an HTTP `429` pause can still cause **today's micro-starvation** under strict priority queues. Our scheduler eliminates both macro and micro starvation through four cooperating mechanisms.

```mermaid
flowchart TD
    subgraph Ingress["1. Reserved Discovery Floor"]
        P1["P1: Listing Poll<br/>Fixed 1 req / 60s (Never Starved)"]
    end

    subgraph Queues["2. Bounded Active & Parked States (SQLite WAL)"]
        L1["Lane 1: Hot (0h - 2h + New Enrichment)<br/>DWRR Quantum = 6 (~55%)"]
        L2["Lane 2: Warm (2h - 24h)<br/>DWRR Quantum = 3 (~27%)"]
        L3["Lane 3: Cold (1d - 14d) + Parked 1-Shots<br/>DWRR Quantum = 2 (~18%)"]
        PARK["Parked States (Zero Polling Cost)<br/>DormantTail (14d->21.5d) | PostCloseAudit (45.5d)"]
        AGING["Lazy Priority Aging per Lane<br/>ORDER BY (Now - NextCheck) / Interval DESC"]
    end

    subgraph Control["3. Anti-Starvation Dispatcher & Flow Control"]
        DWRR["DWRR Round-Robin Dispatcher<br/>Skip-to-Now (No Missed-Tick Debt)"]
        VALVE["Elastic Pressure Valve<br/>Due < 30: 1.0x | 30-99: 1.35x | >=100: 1.75x"]
        BUCKET["TokenBucketRateLimiter<br/>Cap: 28 RPM | Min Spacing: 1.5s | +/-10% Jitter"]
        CB["429 / 403 Adaptive Circuit Breaker<br/>Halve RPM (Floor 6) + Freeze Lane 3 (10m)"]
    end

    subgraph Workers["4. Bounded Execution Pool"]
        POOL["WorkerPool (3-4 Concurrent Workers)"]
        HTTP["Mostaql.com Target"]
    end

    P1 --> BUCKET
    L1 --> AGING
    L2 --> AGING
    L3 --> AGING
    PARK -. "Due at Day 21.5 / 45.5" .-> L3
    AGING --> DWRR
    DWRR --> BUCKET
    VALVE -. "Stretches Next Interval" .-> L1
    VALVE -. "Stretches Next Interval" .-> L2
    VALVE -. "Stretches Next Interval" .-> L3
    BUCKET --> POOL
    POOL --> HTTP
    HTTP -- "HTTP 429 / 403" --> CB
    CB -. "Throttle & Cooldown" .-> BUCKET
    CB -. "Pause Cold Lane" .-> DWRR
```

### Mechanism 1: Hard Convergence Bounds & Zero-Waste Dormant Tail
* **Active Decay Cutoff (Day 14 / $336\text{h}$):** Smooth decay runs exclusively during Days $0\text{–}14$, capturing $>95\%$ of active hiring dynamics.
* **Stagnation Fast-Track:** For any project with $\text{age} > 48\text{h}$ and `unchanged_streak >= 3` (neither `proposal_count` nor `status` changed across 3 consecutive checks), multiply the computed interval by $1.5$ (capped at $720\text{ min}$).
* **Zero-Waste Dormant Tail (Days $14 \rightarrow 21.5$):** Instead of burning 13 dead checks across Days 14–21, open projects transition to `DormantTail` and sleep straight to **Day 21.5** ($516\text{h}$, 12 hours after Mostaql's Day 21 auto-close) for a single confirmation check.
* **1-Shot Post-Close Audit (Day 45.5 / $1092\text{h}$):** Closed projects schedule a single final check 12 hours past Mostaql's 45-day latent hiring window, then transition permanently to `Settled`.
* **Completion Watcher:** Awarded (`InProgress`) projects drop out of fast lanes into a low-frequency 48-hour check until `Completed` or Day 60 ($1440\text{h}$).

### Mechanism 2: Deficit Weighted Round Robin (DWRR)
Strict priority (`if P1 else if P2 else P3`) starves older lanes whenever a burst arrives or after downtime. DWRR allocates bandwidth deterministically in $O(1)$ time:
* **P1 Reserved Floor:** Discovery Poll gets a guaranteed `1 token / 60s` ($< 4\%$ of a $28\text{ RPM}$ cap) and can never be blocked by re-checks.
* **Weighted Quanta (`6 : 3 : 2`):** Under full saturation, **Lane 1 (Hot)** receives $55\%$, **Lane 2 (Warm)** receives $27\%$, and **Lane 3 (Cold + 1-Shot Audits)** is mathematically guaranteed at least **$18\%$** of every cycle.
* **Idle Deficit Reset:** Whenever a lane has no due projects, its deficit counter resets to `0` (preventing burst hoarding) and spare bandwidth flows immediately to non-empty lanes.

### Mechanism 3: Lazy Priority Aging (Relative Lateness)
Sorting solely by `next_recheck_at_utc` fails to distinguish a 2-minute Hot check that is 3 minutes overdue from a 12-hour Cold check that is 3 minutes overdue. Inside every lane, projects are ordered lazily at query time by **Relative Lateness**:

$$\text{Urgency}(p) = \frac{\text{Now} - \text{next\_recheck\_at\_utc}}{\max(1,\; \text{scheduled\_interval\_min})}$$

* A Hot project (`interval = 2m`) that is $2\text{m}$ late has $\text{Urgency} = 1.0$.
* A Warm project (`interval = 30m`) that is $45\text{m}$ late has $\text{Urgency} = 1.5$ and preempts fresher Warm items immediately.

### Mechanism 4: Skip-to-Now + Elastic Pressure Valve + Adaptive Circuit Breaker
1. **Skip-to-Now (No Debt Replay):** After a server restart, Render redeploy, or `429` pause, missed intervals are **never replayed**. An overdue project receives **1 single check now**, and its next schedule is computed fresh from $\text{Now} + I(\text{current\_age})$.
2. **Elastic Pressure Valve (Graceful Degradation):** Every minute, count total due items (`due_count = COUNT(*) WHERE next_recheck_at_utc <= Now`):
   * $\text{due\_count} < 30 \rightarrow M = 1.00$ (Nominal)
   * $30 \le \text{due\_count} < 100 \rightarrow M = 1.35$ (Soft Stretch: intervals widen $35\%$)
   * $\text{due\_count} \ge 100 \rightarrow M = 1.75$ (Backpressure: intervals widen $75\%$ until drained)
   
   Instead of sacrificing entire projects during anomalies, all lanes stretch slightly together until equilibrium restores.
3. **Adaptive `429`/`403` Circuit Breaker:** On any HTTP `429` or `403`, immediately halve active RPM (floor: $6\text{ RPM}$), pause Lane 3 for $10\text{ min}$, and step back up by $+2\text{ RPM}$ after every $5$ consecutive clean minutes.

---

## 4. Project Lifecycle State Machine & Edge Cases

```mermaid
stateDiagram-v2
    [*] --> Active : P1 Discovers Project (Open)

    state Active {
        [*] --> Lane1_Hot : Age 0h - 2h (2m -> 6m)
        Lane1_Hot --> Lane2_Warm : Age >= 2h (6m -> 53m)
        Lane2_Warm --> Lane3_Cold : Age >= 24h (53m -> 12h)
        Lane3_Cold --> Lane3_Cold : Age > 48h & Streak >= 3 (1.5x Fast-Track)
    }

    Active --> DormantTail : Open at Age >= 14d (336h)\nPause polling until Day 21.5
    DormantTail --> PostCloseAudit : Day 21.5 Check -> Closed\n(Tag: AutoClosed_21d)
    DormantTail --> CompletionWatcher : Day 21.5 Check -> InProgress\n(Tag: LateAward_14d_21d)
    DormantTail --> Settled : Day 21.5 Check -> Still Open\n(Tag: Expired_DelayedClose)

    Active --> PostCloseAudit : Closed at Age < 20.5d\n(Tag: ManualClose)
    Active --> PostCloseAudit : Closed at Age >= 20.5d\n(Tag: AutoClosed_21d)

    PostCloseAudit --> CompletionWatcher : Day 45.5 Audit -> InProgress\n(Tag: LatentHire_21d_45d)
    PostCloseAudit --> Settled : Day 45.5 Audit -> Closed/Cancelled

    Active --> CompletionWatcher : Status -> InProgress\n(Poll every 48h, max 60d)
    CompletionWatcher --> Settled : Status -> Completed or Age >= 60d

    Active --> Settled : Status -> Completed / Cancelled

    %% Mostaql Edge Case: Client Reopens a Closed Project
    DormantTail --> Active : P1 Sees Project Reopened\n(reopened_count++)
    PostCloseAudit --> Active : P1 Sees Project Reopened\n(reopened_count++)
    Settled --> Active : P1 Sees Project Reopened\n(reopened_count++)
```

### Key Edge-Case Handling Rules
* **Reopened Projects:** If P1 (`ListingPoll`) observes a `project_id` on page 1 whose stored `tracking_state` is `DormantTail`, `PostCloseAudit`, or `Settled` (and `current_status = 'Closed'`), immediately increment `reopened_count`, record a snapshot with `status = 'Reopened'`, reset `reopened_at_utc = Now`, and re-admit it to `Active` (Lane 2 Warm, using `Now - reopened_at_utc` for its new active window).
* **Manual vs. Auto-Close Classification:**
  * `Closed` first observed at $\text{age} < 20.5\text{ days}$ ($492\text{h}$) $\rightarrow$ `close_reason = 'ManualClose'`.
  * `Closed` first observed at $\text{age} \ge 20.5\text{ days}$ $\rightarrow$ `close_reason = 'AutoClosed_21d'`.
* **HTTP 404 / Deleted Projects:** If a detail fetch returns HTTP `404` or `410` twice consecutively, mark `current_status = 'Deleted'`, `tracking_state = 'Settled'`, and exit tracking immediately.
* **Client 3-Close Cap Tracking:** Increment an owner-level rolling 30-day counter whenever one of their projects lands in `ManualClose` or `AutoClosed_21d` without awarding.

---

## 5. DWRR Dispatch & Circuit Breaker Execution Sequence

```mermaid
sequenceDiagram
    autonumber
    participant Loop as DWRR Worker Loop
    participant DB as SQLite WAL (admin_live.db)
    participant Bucket as TokenBucketRateLimiter
    participant Scraper as MostaqlScraper (HTTP)
    participant Duck as DuckDB 2.0 Telemetry

    loop Every Worker Cycle (4 Concurrent Workers)
        Loop->>DB: Dequeue next due project via DWRR (Quanta 6:3:2) + Lazy Priority Aging
        alt All Lanes Empty
            Loop->>Loop: Sleep 500ms (Yield)
        else Project Acquired (Row Claimed via lease_until_utc)
            Loop->>Bucket: AcquireTokenAsync() (Cap 28 RPM, 1.5s Min Spacing, +/-10% Jitter)
            Bucket-->>Loop: Permit Granted
            Loop->>Scraper: FetchProjectDetailAsync(project_id)
            alt HTTP 200 OK
                Scraper-->>Loop: ProjectDetails + Bids + FieldProvenance
                Loop->>Loop: ComputeNextSchedule(age, status, unchangedStreak, pressureMultiplier)
                Loop->>DB: Upsert project + Insert snapshot + Update next_recheck_at_utc
                Loop->>Duck: Append VARIANT parser_events (Async Batch)
            else HTTP 429 Too Many Requests / 403 Forbidden
                Scraper-->>Loop: RateLimitException
                Loop->>Bucket: TriggerCircuitBreaker() -> Halve RPM (Floor 6) + Freeze Lane 3 (10m)
                Loop->>DB: Release claim & reschedule via Skip-to-Now (+10m backoff)
            end
        end
    end
```

---

## 6. Impact on Analytics & Statistical Integrity

Aligning the analytics layer with Mostaql's 21-day/45-day rules and the Dormant Tail prevents silent bias across the Admin Dashboard:

| Dashboard Metric / Chart | Previous Flaw | Corrected Rule |
| :--- | :--- | :--- |
| **Matured Fill Rate** | Treated Day 14 as matured; undercounted `$500+` awards. | Official Fill Rate computed strictly on **21d+ matured cohorts**, paired with a **45d Audited Fill Rate** (including latent post-close hires). |
| **Recent 14-Day Pulse** | Plotted live Fill Rate % on unmatured days (right-censoring). | Plot **Calendar Flow** (Posted Today vs. Awards Occurring Today from any vintage) + unbiased **Same-Day (24h) Award Rate %**. |
| **Survival Curve** | Stopped at Day 14 with `$500+` still at $12\%$ open. | Extend to **Day 21 Auto-Close Cliff ($0\%$ open)** and shade Days $14\text{–}21$ as an interval-censored **Dormant Tail**. |
| **Time-to-Hire BoxPlot** | Mixing Day 21.5 / 45.5 check boundaries corrupted $P_{90}$ hours. | Compute exact hour quantiles ($P_{25}/P_{50}/P_{75}/P_{90}$) strictly on **Active-Window Awards ($\le 14\text{d}$)**; report **Late / Post-Close Awards ($>14\text{d}$)** separately. |
| **Status Funnel** | Included owner-level `Client Interviewing`; lumped all closures. | Remove owner-level messaging from project funnel; split exits into **Manual Close ($<20.5\text{d}$)**, **Auto-Closed Dead-End (Day 21)**, and **Latent Hire ($21\text{d–}45\text{d}$)**. |
| **GMV & Realization** | Mixed 30-day rolling posts with 30-day awards; implied exact prices. | Label as **Estimated GMV (Budget Midpoint)** and separate **Calendar Cashflow** from **21d+ Cohort Realization**. |

---

## 7. Implementation Blueprint

### A. SQLite Schema Additions (`admin_live.db`)

Add scheduling, leasing, and exit-classification columns to `projects` plus a covering index for $O(\log N)$ DWRR lane selection:

```sql
-- Scheduling & Lifecycle Columns on `projects`
ALTER TABLE projects ADD COLUMN tracking_state         TEXT NOT NULL DEFAULT 'Active'; -- Active, DormantTail, PostCloseAudit, CompletionWatcher, Settled
ALTER TABLE projects ADD COLUMN close_reason           TEXT;                           -- ManualClose, AutoClosed_21d, Expired_DelayedClose, Deleted
ALTER TABLE projects ADD COLUMN award_window           TEXT;                           -- Active_0_14d, Late_14_21d, Latent_21_45d
ALTER TABLE projects ADD COLUMN lane                   INTEGER NOT NULL DEFAULT 1;     -- 1=Hot, 2=Warm, 3=Cold/Parked
ALTER TABLE projects ADD COLUMN scheduled_interval_min REAL NOT NULL DEFAULT 2.0;
ALTER TABLE projects ADD COLUMN unchanged_streak       INTEGER NOT NULL DEFAULT 0;
ALTER TABLE projects ADD COLUMN reopened_count         INTEGER NOT NULL DEFAULT 0;
ALTER TABLE projects ADD COLUMN reopened_at_utc        TEXT;
ALTER TABLE projects ADD COLUMN next_recheck_at_utc    TEXT NOT NULL;
ALTER TABLE projects ADD COLUMN lease_until_utc        TEXT;                           -- Prevents duplicate pickup across concurrent workers

-- Composite Index for Fast Lane + Due Lookups
CREATE INDEX idx_projects_dwrr_due
    ON projects (tracking_state, lane, next_recheck_at_utc)
    WHERE tracking_state IN ('Active', 'DormantTail', 'PostCloseAudit', 'CompletionWatcher');
```

### B. Atomic Claim Query with Lazy Priority Aging (SQLite)

Because `WorkerPool` runs 3–4 concurrent workers, claim the next due project atomically using SQLite's `UPDATE ... RETURNING` (setting a 2-minute lease so crashed workers never lock a row permanently):

```sql
UPDATE projects
SET lease_until_utc = datetime(@nowUtc, '+2 minutes')
WHERE project_id = (
    SELECT project_id
    FROM projects
    WHERE tracking_state IN ('Active', 'DormantTail', 'PostCloseAudit', 'CompletionWatcher')
      AND lane = @lane
      AND next_recheck_at_utc <= @nowUtc
      AND (lease_until_utc IS NULL OR lease_until_utc <= @nowUtc)
    ORDER BY
        -- Lazy Priority Aging: most relatively overdue item rises to the top
        ((julianday(@nowUtc) - julianday(next_recheck_at_utc)) * 1440.0)
        / MAX(1.0, scheduled_interval_min) DESC
    LIMIT 1
)
RETURNING
    project_id,
    url,
    published_at_utc,
    reopened_at_utc,
    current_status,
    current_proposal_count,
    tracking_state,
    unchanged_streak;
```

### C. Core C# Implementation (`MostaqlK.Engine`)

#### 1. Configuration Options (`SchedulerOptions.cs`)

```csharp
public sealed class SchedulerOptions
{
    // Rate Limiter & Burst Guard (Mostaql cliff ~220 burst requests)
    public double SteadyMaxRpm { get; set; } = 28.0;
    public double CircuitBreakerFloorRpm { get; set; } = 6.0;
    public int WorkerCount { get; set; } = 4;
    public int MinSpacingMs { get; set; } = 1500;
    public double JitterPercent { get; set; } = 0.10;
    public int RateLimitCooldownMinutes { get; set; } = 10;

    // P1 Reserved Floor & P2 Smooth Decay
    public int P1DiscoveryIntervalSeconds { get; set; } = 60;
    public double P2MinIntervalMinutes { get; set; } = 2.0;
    public double P2MaxIntervalMinutes { get; set; } = 720.0; // 2 req/day

    // Mostaql Lifecycle Boundaries (Hours)
    public double ActiveCutoffHours { get; set; } = 14.0 * 24.0;      // 336h (Day 14)
    public double ManualCloseCutoffHours { get; set; } = 20.5 * 24.0; // 492h (Day 20.5)
    public double AutoCloseCheckHours { get; set; } = 21.5 * 24.0;    // 516h (Day 21.5)
    public double LatentHireAuditHours { get; set; } = 45.5 * 24.0;   // 1092h (Day 45.5)
    public double CompletionWatcherHours { get; set; } = 48.0;        // Every 48h
    public double CompletionMaxAgeHours { get; set; } = 60.0 * 24.0;  // 1440h (Day 60)

    // DWRR Quanta & Stagnation Fast-Track
    public int[] LaneQuanta { get; set; } = [6, 3, 2]; // Hot, Warm, Cold
    public double StagnationAgeHours { get; set; } = 48.0;
    public int StagnationStreakThreshold { get; set; } = 3;
    public double StagnationMultiplier { get; set; } = 1.5;

    // Elastic Pressure Valve Thresholds
    public int PressureSoftThreshold { get; set; } = 30;
    public int PressureHighThreshold { get; set; } = 100;
    public double PressureSoftMultiplier { get; set; } = 1.35;
    public double PressureHighMultiplier { get; set; } = 1.75;
}
```

#### 2. Schedule Calculator & DWRR Dispatcher (`AntiStarvationScheduler.cs`)

```csharp
public enum TrackingState
{
    Active,
    DormantTail,
    PostCloseAudit,
    CompletionWatcher,
    Settled
}

public sealed record ScheduleDecision(
    TimeSpan? Delay,
    int Lane,
    TrackingState NextState,
    string? CloseReason = null,
    string? AwardWindow = null);

public sealed class AntiStarvationScheduler
{
    private readonly SchedulerOptions _opt;
    private readonly int[] _deficit;
    private readonly object _dwrrLock = new();
    private int _cursor;
    private DateTimeOffset _lane3FrozenUntilUtc = DateTimeOffset.MinValue;

    public AntiStarvationScheduler(SchedulerOptions options)
    {
        _opt = options;
        _deficit = new int[options.LaneQuanta.Length];
    }

    public double ComputePressureMultiplier(int totalDueCount)
    {
        if (totalDueCount >= _opt.PressureHighThreshold) return _opt.PressureHighMultiplier;
        if (totalDueCount >= _opt.PressureSoftThreshold) return _opt.PressureSoftMultiplier;
        return 1.0;
    }

    public void FreezeColdLane(TimeSpan duration)
    {
        lock (_dwrrLock)
        {
            _lane3FrozenUntilUtc = DateTimeOffset.UtcNow.Add(duration);
        }
    }

    public ScheduleDecision ComputeNextSchedule(
        DateTimeOffset publishedAtUtc,
        DateTimeOffset? reopenedAtUtc,
        DateTimeOffset nowUtc,
        string currentStatus,
        TrackingState previousState,
        int unchangedStreak,
        double pressureMultiplier)
    {
        // Measure decay window from reopenedAtUtc if the project was reopened
        var anchorUtc = reopenedAtUtc ?? publishedAtUtc;
        double ageHours = Math.Max(0.0, (nowUtc - anchorUtc).TotalHours);
        double totalAgeHours = Math.Max(0.0, (nowUtc - publishedAtUtc).TotalHours);

        // 1. Terminal outcomes
        if (currentStatus is "Completed" or "Cancelled" or "Deleted")
            return new ScheduleDecision(null, 3, TrackingState.Settled);

        // 2. Awarded (InProgress) -> tag award window & switch to 48h CompletionWatcher
        if (currentStatus == "InProgress")
        {
            string? awardWindow = previousState switch
            {
                TrackingState.Active => "Active_0_14d",
                TrackingState.DormantTail => "Late_14_21d",
                TrackingState.PostCloseAudit => "Latent_21_45d",
                _ => null
            };

            if (totalAgeHours >= _opt.CompletionMaxAgeHours)
                return new ScheduleDecision(null, 3, TrackingState.Settled, AwardWindow: awardWindow);

            return new ScheduleDecision(
                TimeSpan.FromHours(_opt.CompletionWatcherHours),
                Lane: 3,
                NextState: TrackingState.CompletionWatcher,
                AwardWindow: awardWindow);
        }

        // 3. Closed -> classify ManualClose vs AutoClosed_21d, schedule 1-shot Day 45.5 audit
        if (currentStatus == "Closed")
        {
            string closeReason = totalAgeHours < _opt.ManualCloseCutoffHours
                ? "ManualClose"
                : "AutoClosed_21d";

            if (totalAgeHours < _opt.LatentHireAuditHours)
            {
                return new ScheduleDecision(
                    TimeSpan.FromHours(_opt.LatentHireAuditHours - totalAgeHours),
                    Lane: 3,
                    NextState: TrackingState.PostCloseAudit,
                    CloseReason: closeReason);
            }

            return new ScheduleDecision(null, 3, TrackingState.Settled, CloseReason: closeReason);
        }

        // 4. Still Open past Day 21.5 -> settle as delayed/expired to enforce bounded set
        if (ageHours >= _opt.AutoCloseCheckHours)
            return new ScheduleDecision(null, 3, TrackingState.Settled, CloseReason: "Expired_DelayedClose");

        // 5. Dead-End Dormant Tail (Day 14 -> Day 21.5): pause polling until Day 21.5 check
        if (ageHours >= _opt.ActiveCutoffHours)
        {
            return new ScheduleDecision(
                TimeSpan.FromHours(_opt.AutoCloseCheckHours - ageHours),
                Lane: 3,
                NextState: TrackingState.DormantTail);
        }

        // 6. Active Smooth Decay (0h -> Day 14): 2 min -> 720 min (2 req/day)
        double span = _opt.P2MaxIntervalMinutes - _opt.P2MinIntervalMinutes;
        double baseMinutes = Math.Min(
            _opt.P2MaxIntervalMinutes,
            _opt.P2MinIntervalMinutes + (span / _opt.ActiveCutoffHours) * ageHours);

        // Stagnation fast-track for silent projects > 48h old
        if (ageHours > _opt.StagnationAgeHours && unchangedStreak >= _opt.StagnationStreakThreshold)
            baseMinutes = Math.Min(_opt.P2MaxIntervalMinutes, baseMinutes * _opt.StagnationMultiplier);

        // Elastic pressure multiplier + randomized jitter
        double jitter = (1.0 - _opt.JitterPercent) + Random.Shared.NextDouble() * (2.0 * _opt.JitterPercent);
        double finalMinutes = Math.Clamp(
            baseMinutes * pressureMultiplier * jitter,
            _opt.P2MinIntervalMinutes,
            _opt.P2MaxIntervalMinutes);

        int lane = ageHours < 2.0 ? 1 : (ageHours < 24.0 ? 2 : 3);
        return new ScheduleDecision(TimeSpan.FromMinutes(finalMinutes), lane, TrackingState.Active);
    }

    /// <summary>
    /// Thread-safe DWRR lane selector. Guarantees 6:3:2 bandwidth share under saturation
    /// while respecting Lane 3 circuit-breaker cooldowns.
    /// </summary>
    public async Task<TProject?> DequeueNextAsync<TProject>(
        Func<int, CancellationToken, Task<TProject?>> tryClaimFromLaneAsync,
        CancellationToken ct) where TProject : class
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int lane;
            lock (_dwrrLock)
            {
                int idx = _cursor;
                lane = idx + 1;

                // Skip Lane 3 during active 429/403 cooldown
                if (lane == 3 && DateTimeOffset.UtcNow < _lane3FrozenUntilUtc)
                {
                    _deficit[idx] = 0;
                    _cursor = (_cursor + 1) % 3;
                    continue;
                }

                if (_deficit[idx] <= 0)
                    _deficit[idx] += _opt.LaneQuanta[idx];
            }

            var claimed = await tryClaimFromLaneAsync(lane, ct);

            lock (_dwrrLock)
            {
                int idx = lane - 1;
                if (claimed is not null)
                {
                    _deficit[idx] -= 1;
                    if (_deficit[idx] <= 0)
                        _cursor = (_cursor + 1) % 3;
                    return claimed;
                }

                // Lane empty: clear deficit so idle lanes cannot hoard burst credit
                _deficit[idx] = 0;
                _cursor = (_cursor + 1) % 3;
            }
        }

        return null;
    }
}
```

#### 3. Adaptive Rate Limiter Guardrails (`AdaptiveRateLimiter.cs`)

Key behaviors to integrate into the existing `TokenBucketRateLimiter`:
* **Dynamic Minimum Spacing:** Replace the hardcoded $1\text{s}$ cap with `Math.Max(MinSpacingMs, 60000.0 / activeRpm)` plus $\pm 10\%$ jitter.
* **P1 Priority Bypass:** Maintain a tiny dedicated reserve (`1 permit / 60s`) for `ListingPoll` so P1 executes on time even when workers are draining a backlog.
* **Circuit Breaker Hooks:**
  * `OnRateLimited()` (HTTP `429`/`403`): `activeRpm = Math.Max(FloorRpm, activeRpm * 0.5)`, call `scheduler.FreezeColdLane(TimeSpan.FromMinutes(10))`, reset clean-minute counter.
  * `OnCleanWindowElapsed()` (every 5 minutes with zero `429`/`403`): `activeRpm = Math.Min(SteadyMaxRpm, activeRpm + 2.0)`.

---

## 8. Master Parameter Reference

| Parameter | Default Value | Safe Range | Engineering Rationale |
| :--- | :---: | :---: | :--- |
| `P1DiscoveryIntervalSeconds` | `60s` | `45s – 90s` | Reserved $1.0\text{ RPM}$ floor catches $\approx 120$ daily projects within 1 minute of publish. |
| `P2MinIntervalMinutes` | `2 min` | `2 – 5 min` | High-resolution bid velocity & Golden Window tracking during the first 2 hours. |
| `P2MaxIntervalMinutes` | `720 min` ($12\text{h}$) | `480 – 720 min` | Reaches exactly $2\text{ req/day}$ at Day 14 without wasting calls on quiet projects. |
| `ActiveCutoffHours` | `336h` (Day 14) | `240h – 336h` | Transitions aging projects to Zero-Waste Dormant Tail before Mostaql's Day 21 cliff. |
| `ManualCloseCutoffHours` | `492h` (Day 20.5) | `480h – 498h` | Cleanly separates active client closures from automated Day 21 expirations. |
| `AutoCloseCheckHours` | `516h` (Day 21.5) | `510h – 528h` | 12-hour buffer past Mostaql's 21-day boundary to confirm final `AutoClosed_21d` state. |
| `LatentHireAuditHours` | `1092h` (Day 45.5) | `1086h – 1104h` | Single 1-shot audit 12 hours past Mostaql's 45-day post-close hiring window. |
| `LaneQuanta` (Hot:Warm:Cold) | `6 : 3 : 2` | `5:3:2` to `7:3:2` | Guarantees Cold lane $\ge 18\%$ share under saturation, eliminating micro-starvation. |
| `SteadyMaxRpm` | `28 RPM` | `20 – 35 RPM` | Provides $>2\times$ headroom over $11.47\text{ RPM}$ steady-state while avoiding the $\approx 220$ burst cliff. |
| `WorkerCount` | `4` | `3 – 5` | Saturates $28\text{ RPM}$ smoothly with $1\text{–}2\text{s}$ response latency without burst spikes. |
| `MinSpacingMs` | `1500 ms` | `1200 – 2000 ms` | Smooths request pacing into human-like intervals; prevents burst bursts of 20+ calls. |
| `StagnationMultiplier` | `1.5x` | `1.3x – 2.0x` | Gently backs off silent projects older than 48h after 3 unchanged checks. |
| `PressureSoft / High` | `30 / 100 due` | `25–50 / 80–150` | Activates $1.35\times$ / $1.75\text{x}$ interval stretching to drain spikes without dropping projects. |

---

## 9. Verification & Stress-Test Checklist

Before deploying `MostaqlK.Admin` to Render or Railway, validate the scheduler against these five invariants in unit/simulation tests:

* [ ] **365-Day Monte Carlo Simulation:** Simulate $120$ projects/day for 365 simulated days (with $40\%$ ghost projects). Confirm active queue size converges by Day 14 and total RPM stays flat at $\approx 11.5\text{ RPM}$ through Day 365.
* [ ] **Starvation Proof Under $3\times$ Burst:** Inject $360$ projects in 1 hour while saturating the $28\text{ RPM}$ cap. Verify Lane 3 (Cold) still receives $\ge 18\%$ of tokens and P1 executes every $60\text{s}$.
* [ ] **Skip-to-Now Recovery After 6h Outage:** Pause the dispatcher for 6 simulated hours, then resume. Confirm each overdue project receives exactly **1** catch-up check (not 6–180 replayed ticks) and `due_count` drains cleanly via the Elastic Pressure Valve.
* [ ] **429 Circuit Breaker Ramp:** Inject 2 consecutive HTTP `429` responses. Verify RPM drops immediately by $50\%$, Lane 3 freezes for $10\text{ min}$, and RPM steps back up $+2\text{ RPM}$ per $5$ clean minutes.
* [ ] **Reopened Project Re-Admission:** Transition a project to `DormantTail` / `PostCloseAudit`, then surface its ID in P1's listing feed. Verify `reopened_count` increments, `tracking_state` returns to `Active`, and original `published_at_utc` is preserved.