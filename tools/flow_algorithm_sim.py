"""Executable Phase 3 / Phase 6 reference model for MostaqlK flow control.

Companion simulation to:
- docs/architecture/flow-algorithm-spec.md
- apps/admin/src/MostaqlK.Admin/Ingestion/LifecyclePolicy.cs
- capabilities/MostaqlK.Capabilities/Core/FlowControl/SurfaceFlowEnvelope.cs
- apps/admin/src/MostaqlK.Admin/Ingestion/AdminIngestionStore.cs (PruneRetentionAsync)

Future agents modifying lifecycle intervals, elastic pressure multipliers, per-source
RPM budgets, or operational SQLite retention TTLs MUST re-run this script and update
Section 5 of docs/architecture/flow-algorithm-spec.md with the newly computed figures.

Usage:
    python tools/flow_algorithm_sim.py
    python tools/flow_algorithm_sim.py --days 90 --mostaql-rates 75,125,200,300
    python tools/flow_algorithm_sim.py --seed 7 --outage-hours 6 --throttle-days 4

Standard library only (no external dependencies).
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import heapq
import random
from typing import Callable


# =============================================================================
# Tagged Inputs (GIVEN / ASSUMED / UNKNOWN)
# =============================================================================

# GIVEN — Owner / codebase constants (LifecyclePolicy.cs, AdminRuntimeSettings.cs, *Source.cs)
MOSTAQL_ADMIN_WORK_RPM: float = 27.0       # 28 total RPM - 1 reserved discovery RPM
MOSTAQL_THROTTLED_WORK_RPM: float = 13.5   # After single 429 halving (50%)
MOSTAQL_UNCONFIGURED_WORK_RPM: float = 1.0 # Default MostaqlSource.DefaultRequestsPerMinute (2) - 1
NAFEZLY_UPWORK_WORK_RPM: float = 5.0       # 6 total RPM - 1 reserved discovery RPM
NAFEZLY_UPWORK_THROTTLED_RPM: float = 2.5  # After single 429 halving (50%)

HOT_BOUNDARY_HOURS: float = 2.0
WARM_BOUNDARY_HOURS: float = 24.0
ACTIVE_CUTOFF_DAYS: float = 14.0
AUTO_CLOSE_CHECK_DAYS: float = 21.5
MAX_INTERVAL_MINUTES: float = 720.0
DEFAULT_P2_HOT_MINUTES: float = 2.0
DEFAULT_WARM_END_MINUTES: float = 53.3333333333

# GIVEN — PruneRetentionAsync TTLs (AdminIngestionStore.cs)
TELEMETRY_RETENTION_DAYS: int = 14
OUTBOX_RETENTION_DAYS: int = 14
JOB_RUNS_RETENTION_DAYS: int = 30
WORK_ITEMS_RETENTION_DAYS: int = 30

# ASSUMED — Stress-test workload defaults
DEFAULT_MOSTAQL_RATES: tuple[int, ...] = (75, 125, 200, 300)  # 75/125/200 given; 300 assumed stress
DEFAULT_TIGHT_RATES: tuple[int, ...] = (25, 50, 80, 125)      # Nafezly / Upwork sweep range
DIURNAL_DAY_MULTIPLIER: float = 1.6                           # 12h daytime wave
DIURNAL_NIGHT_MULTIPLIER: float = 0.4                         # 12h nighttime wave

# UNKNOWN — Early-exit survival curve (swept at 0% worst case and 50% realistic days 1..7)
REALISTIC_EARLY_EXIT_DAYS: float = 5.0
WORST_CASE_EARLY_EXIT_PROB: float = 0.0
REALISTIC_EARLY_EXIT_PROB: float = 0.5

# ASSUMED — Operational SQLite row emission estimates per day (for 90-day retention projection)
EST_TELEMETRY_ROWS_PER_PROJECT: int = 16
EST_JOB_RUNS_PER_DAY: int = 480
EST_OUTBOX_ROWS_PER_PROJECT: int = 9
EST_WORK_ITEMS_PER_PROJECT: int = 2

IntervalFn = Callable[[float, int, int, float], tuple[str, float]]


@dataclass(frozen=True)
class SimulationSummary:
    name: str
    max_due: int
    end_due_d15: int
    end_due_d22: int
    end_due_final: int
    max_lateness_ratio: float
    hot_served: int
    warm_served: int
    cold_served: int


# =============================================================================
# Candidate Designs (Pure Functions)
# =============================================================================

def candidate_a_current(
    age_h: float,
    unchanged_streak: int,
    due_count: int,
    work_rpm: float = MOSTAQL_ADMIN_WORK_RPM,
) -> tuple[str, float]:
    """Candidate A (legacy baseline): fixed 2m Hot -> 53.3m Warm -> 720m Cold, step 1.0/1.35/1.75x."""
    _ = work_rpm
    if age_h < HOT_BOUNDARY_HOURS:
        lane = "Hot"
        base = DEFAULT_P2_HOT_MINUTES + (age_h / HOT_BOUNDARY_HOURS) * 4.0
    elif age_h < WARM_BOUNDARY_HOURS:
        lane = "Warm"
        progress = (age_h - HOT_BOUNDARY_HOURS) / (WARM_BOUNDARY_HOURS - HOT_BOUNDARY_HOURS)
        base = 6.0 + progress * (DEFAULT_WARM_END_MINUTES - 6.0)
    else:
        lane = "Cold"
        progress = (age_h - WARM_BOUNDARY_HOURS) / (ACTIVE_CUTOFF_DAYS * 24.0 - WARM_BOUNDARY_HOURS)
        base = DEFAULT_WARM_END_MINUTES + progress * (MAX_INTERVAL_MINUTES - DEFAULT_WARM_END_MINUTES)

    if age_h > 48.0 and unchanged_streak >= 3:
        base = min(MAX_INTERVAL_MINUTES, base * 1.5)

    pressure = 1.75 if due_count >= 100 else (1.35 if due_count >= 30 else 1.0)
    return lane, max(DEFAULT_P2_HOT_MINUTES, min(MAX_INTERVAL_MINUTES, base * pressure))


def candidate_b_elastic(
    age_h: float,
    unchanged_streak: int,
    due_count: int,
    work_rpm: float = MOSTAQL_ADMIN_WORK_RPM,
) -> tuple[str, float]:
    """Candidate B (runner-up): keeps 2m Hot baseline, replaces step cliff with continuous 1.0..6.0x stretch."""
    if age_h < HOT_BOUNDARY_HOURS:
        lane = "Hot"
        base = DEFAULT_P2_HOT_MINUTES + (age_h / HOT_BOUNDARY_HOURS) * 4.0
    elif age_h < WARM_BOUNDARY_HOURS:
        lane = "Warm"
        progress = (age_h - HOT_BOUNDARY_HOURS) / (WARM_BOUNDARY_HOURS - HOT_BOUNDARY_HOURS)
        base = 6.0 + progress * (DEFAULT_WARM_END_MINUTES - 6.0)
    else:
        lane = "Cold"
        progress = (age_h - WARM_BOUNDARY_HOURS) / (ACTIVE_CUTOFF_DAYS * 24.0 - WARM_BOUNDARY_HOURS)
        base = DEFAULT_WARM_END_MINUTES + progress * (MAX_INTERVAL_MINUTES - DEFAULT_WARM_END_MINUTES)

    if age_h > 48.0 and unchanged_streak >= 3:
        base = min(MAX_INTERVAL_MINUTES, base * 1.5)

    target_due = max(5.0, work_rpm * 2.0)
    pressure = min(6.0, 1.0 + max(0.0, (due_count - target_due * 0.5) / target_due))
    return lane, max(DEFAULT_P2_HOT_MINUTES, min(MAX_INTERVAL_MINUTES, base * pressure))


def candidate_c_budget_elastic(
    age_h: float,
    unchanged_streak: int,
    due_count: int,
    work_rpm: float = MOSTAQL_ADMIN_WORK_RPM,
) -> tuple[str, float]:
    """Candidate C (chosen — mirrors LifecyclePolicy.Compute when effectiveWorkRpm is supplied)."""
    effective_rpm = max(1.0, work_rpm)
    hot_start = DEFAULT_P2_HOT_MINUTES
    warm_end = DEFAULT_WARM_END_MINUTES
    if effective_rpm < 20.0:
        budget_scale = min(20.0 / effective_rpm, 2.5)
        hot_start = min(15.0, DEFAULT_P2_HOT_MINUTES * budget_scale)
        warm_end = min(180.0, DEFAULT_WARM_END_MINUTES * budget_scale)

    if age_h < HOT_BOUNDARY_HOURS:
        lane = "Hot"
        hot_span = max(4.0, (hot_start * 3.0) - hot_start)
        base = hot_start + (age_h / HOT_BOUNDARY_HOURS) * hot_span
    elif age_h < WARM_BOUNDARY_HOURS:
        lane = "Warm"
        warm_start = hot_start * 3.0 if effective_rpm < 20.0 else 6.0
        progress = (age_h - HOT_BOUNDARY_HOURS) / (WARM_BOUNDARY_HOURS - HOT_BOUNDARY_HOURS)
        base = warm_start + progress * (warm_end - warm_start)
    else:
        lane = "Cold"
        progress = (age_h - WARM_BOUNDARY_HOURS) / (ACTIVE_CUTOFF_DAYS * 24.0 - WARM_BOUNDARY_HOURS)
        base = warm_end + progress * (MAX_INTERVAL_MINUTES - warm_end)

    if age_h > 48.0 and unchanged_streak >= 3:
        base = min(MAX_INTERVAL_MINUTES, base * 1.5)

    target_due = max(5.0, effective_rpm * 2.0)
    pressure = min(6.0, 1.0 + max(0.0, (due_count - target_due * 0.5) / target_due))
    return lane, max(hot_start, min(MAX_INTERVAL_MINUTES, base * pressure))


# =============================================================================
# Analytical Per-Item Walk
# =============================================================================

def walk_item(
    interval_fn: IntervalFn,
    unchanged_after_48h: bool = True,
    due_count: int = 0,
    early_exit_days: float | None = None,
    work_rpm: float = MOSTAQL_ADMIN_WORK_RPM,
) -> tuple[int, dict[str, int]]:
    """Walks one item from discovery (t=0) through exit/cutoff, returning total requests (+2 initial & close)."""
    t_min = 0.0
    cutoff_min = (early_exit_days if early_exit_days is not None else ACTIVE_CUTOFF_DAYS) * 1440.0
    counts = {"Hot": 0, "Warm": 0, "Cold": 0}
    streak = 0
    while t_min < cutoff_min:
        lane, iv = interval_fn(t_min / 60.0, streak if unchanged_after_48h else 0, due_count, work_rpm)
        counts[lane] += 1
        t_min += iv
        if t_min > 48.0 * 60.0:
            streak += 1
    return sum(counts.values()) + 2, counts


# =============================================================================
# Discrete-Time Multi-Day Queue Simulation
# =============================================================================

def simulate_horizon(
    name: str,
    interval_fn: IntervalFn,
    arrival_per_day: int,
    work_rpm: float,
    days: int = 30,
    outage_day: int = 15,
    outage_hours: int = 4,
    throttle_day: int = 20,
    throttle_days: int = 3,
    early_exit_prob: float = WORST_CASE_EARLY_EXIT_PROB,
    seed: int = 42,
) -> SimulationSummary:
    """Simulates skip-to-now scheduling under diurnal load, outage, and sustained 50% 429 throttle."""
    rng = random.Random(seed)
    heap: list[tuple[float, int, float, float, int, float]] = []
    next_id = 0
    max_due = 0
    max_lateness_ratio = 0.0
    lane_served = {"Hot": 0, "Warm": 0, "Cold": 0}
    due_at_end_of_days: list[int] = []
    acc_arr = 0.0

    for m in range(days * 1440):
        hour = (m // 60) % 24
        diurnal = DIURNAL_DAY_MULTIPLIER if 8 <= hour < 20 else DIURNAL_NIGHT_MULTIPLIER
        acc_arr += (arrival_per_day / 1440.0) * diurnal
        while acc_arr >= 1.0:
            acc_arr -= 1.0
            exit_days = ACTIVE_CUTOFF_DAYS
            if early_exit_prob > 0.0 and rng.random() < early_exit_prob:
                exit_days = rng.uniform(1.0, 7.0)
            heapq.heappush(heap, (float(m), next_id, float(m), float(m) + exit_days * 1440.0, 0, DEFAULT_P2_HOT_MINUTES))
            next_id += 1

        in_outage = outage_day * 1440 <= m < outage_day * 1440 + outage_hours * 60
        in_throttle = throttle_day * 1440 <= m < (throttle_day + throttle_days) * 1440
        eff_rpm = 0 if in_outage else (int(max(1.0, work_rpm * 0.5)) if in_throttle else int(work_rpm))

        due_list = []
        while heap and heap[0][0] <= m:
            due_list.append(heapq.heappop(heap))
        due_count = len(due_list)
        if due_count > max_due:
            max_due = due_count

        # Relative-lateness ordering (matches AdminIngestionStore.EnqueueDueLifecycleBatchAsync)
        if due_count > eff_rpm and eff_rpm > 0:
            due_list.sort(key=lambda x: (m - x[0]) / max(1.0, x[5]), reverse=True)

        served_now = due_list[:eff_rpm]
        for item in due_list[eff_rpm:]:
            heapq.heappush(heap, item)

        for (due_m, iid, cr_m, ex_m, streak, prev_iv) in served_now:
            lateness = (m - due_m) / max(1.0, prev_iv)
            if lateness > max_lateness_ratio:
                max_lateness_ratio = lateness
            if m >= ex_m:
                continue
            age_h = (m - cr_m) / 60.0
            lane, iv = interval_fn(age_h, streak, due_count, float(eff_rpm if eff_rpm > 0 else work_rpm))
            lane_served[lane] += 1
            new_streak = streak + 1 if age_h > 48.0 else streak
            # Skip-to-now: schedule strictly from `m`, never replay missed intervals as debt.
            heapq.heappush(heap, (m + iv, iid, cr_m, ex_m, new_streak, iv))

        if (m + 1) % 1440 == 0:
            due_at_end_of_days.append(due_count)

    d15_idx = min(max(0, outage_day - 1), len(due_at_end_of_days) - 1)
    d22_idx = min(max(0, throttle_day + throttle_days - 2), len(due_at_end_of_days) - 1)
    return SimulationSummary(
        name=name,
        max_due=max_due,
        end_due_d15=due_at_end_of_days[d15_idx],
        end_due_d22=due_at_end_of_days[d22_idx],
        end_due_final=due_at_end_of_days[-1],
        max_lateness_ratio=max_lateness_ratio,
        hot_served=lane_served["Hot"],
        warm_served=lane_served["Warm"],
        cold_served=lane_served["Cold"],
    )


def project_retention_rows(daily_projects: int, horizon_days: int) -> tuple[dict[str, int], dict[str, int]]:
    """Projects SQLite operational table row counts (unbounded vs PruneRetentionAsync TTLs)."""
    unbounded = {
        "telemetry_events": daily_projects * EST_TELEMETRY_ROWS_PER_PROJECT * horizon_days,
        "job_runs": EST_JOB_RUNS_PER_DAY * horizon_days,
        "ingestion_outbox": daily_projects * EST_OUTBOX_ROWS_PER_PROJECT * horizon_days,
        "admin_work_items": daily_projects * EST_WORK_ITEMS_PER_PROJECT * horizon_days,
    }
    bounded = {
        "telemetry_events": daily_projects * EST_TELEMETRY_ROWS_PER_PROJECT * min(horizon_days, TELEMETRY_RETENTION_DAYS),
        "job_runs": EST_JOB_RUNS_PER_DAY * min(horizon_days, JOB_RUNS_RETENTION_DAYS),
        "ingestion_outbox": daily_projects * EST_OUTBOX_ROWS_PER_PROJECT * min(horizon_days, OUTBOX_RETENTION_DAYS),
        "admin_work_items": daily_projects * EST_WORK_ITEMS_PER_PROJECT * min(horizon_days, WORK_ITEMS_RETENTION_DAYS),
    }
    return unbounded, bounded


def _parse_rates(raw: str) -> tuple[int, ...]:
    values = tuple(int(part.strip()) for part in raw.split(",") if part.strip())
    if not values or any(v <= 0 for v in values):
        raise argparse.ArgumentTypeError("Rates must be positive comma-separated integers.")
    return values


def main() -> int:
    parser = argparse.ArgumentParser(description="MostaqlK flow-algorithm simulation reference model.")
    parser.add_argument("--seed", type=int, default=42, help="Deterministic RNG seed (default: 42).")
    parser.add_argument("--days", type=int, default=30, help="Discrete-time simulation horizon in days (default: 30).")
    parser.add_argument("--outage-hours", type=int, default=4, help="Outage duration on day 15 in hours (default: 4).")
    parser.add_argument("--throttle-days", type=int, default=3, help="50%% 429 throttle duration starting day 20 (default: 3).")
    parser.add_argument("--mostaql-rates", type=_parse_rates, default=DEFAULT_MOSTAQL_RATES, help="Comma-separated Mostaql daily arrival rates.")
    parser.add_argument("--retention-days", type=int, default=90, help="SQLite retention projection horizon in days (default: 90).")
    args = parser.parse_args()

    print("=== 1. PER-ITEM LIFETIME REQUESTS (COMPUTED) ===")
    walk_cases = [
        ("Cand-A Current (no pressure, unchanged>48h)", candidate_a_current, True, 0, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-A Current (worst-case, 0% unchanged)", candidate_a_current, False, 0, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-A Current (1.75x pressure, 0% unchg)", candidate_a_current, False, 150, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-A Current (realistic 5d exit)", candidate_a_current, True, 0, REALISTIC_EARLY_EXIT_DAYS, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-C @27RPM (no pressure, unchanged>48h)", candidate_c_budget_elastic, True, 0, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-C @27RPM (worst-case, 0% unchanged)", candidate_c_budget_elastic, False, 0, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-C @27RPM (6x pressure, 0% unchg)", candidate_c_budget_elastic, False, 500, None, MOSTAQL_ADMIN_WORK_RPM),
        ("Cand-C @5RPM (Nafezly/Upwork, 0% unchg)", candidate_c_budget_elastic, False, 0, None, NAFEZLY_UPWORK_WORK_RPM),
    ]
    for label, fn, unchg, due, exit_d, rpm in walk_cases:
        total, c = walk_item(fn, unchg, due, exit_d, rpm)
        print(f"{label:46s}: total={total:4d} (Hot={c['Hot']:2d}, Warm={c['Warm']:2d}, Cold={c['Cold']:3d})")

    print("\n=== 2. MOSTAQL STEADY-STATE WORK RPM DEMAND (COMPUTED) ===")
    print(f"Budgets: Admin={MOSTAQL_ADMIN_WORK_RPM:.1f} RPM | 1x429={MOSTAQL_THROTTLED_WORK_RPM:.1f} RPM | Unconfigured={MOSTAQL_UNCONFIGURED_WORK_RPM:.1f} RPM")
    for rate in args.mostaql_rates:
        cur_real = walk_item(candidate_a_current, True, 0, REALISTIC_EARLY_EXIT_DAYS)[0] * rate / 1440.0
        cur_wc = walk_item(candidate_a_current, False, 0, None)[0] * rate / 1440.0
        cur_p175 = walk_item(candidate_a_current, False, 150, None)[0] * rate / 1440.0
        c_real = walk_item(candidate_c_budget_elastic, True, 0, REALISTIC_EARLY_EXIT_DAYS, MOSTAQL_ADMIN_WORK_RPM)[0] * rate / 1440.0
        c_wc = walk_item(candidate_c_budget_elastic, False, 0, None, MOSTAQL_ADMIN_WORK_RPM)[0] * rate / 1440.0
        c_p6 = walk_item(candidate_c_budget_elastic, False, 500, None, MOSTAQL_ADMIN_WORK_RPM)[0] * rate / 1440.0
        print(f"{rate:3d}/day | Cur: real={cur_real:5.2f} wc={cur_wc:5.2f} wc@1.75x={cur_p175:5.2f} | CandC: real={c_real:5.2f} wc={c_wc:5.2f} wc@6x={c_p6:5.2f}")

    print(f"\n=== 3. NAFEZLY / UPWORK ({NAFEZLY_UPWORK_WORK_RPM:.1f} WORK RPM CEILING, 1x429 = {NAFEZLY_UPWORK_THROTTLED_RPM:.1f} RPM) ===")
    for rate in DEFAULT_TIGHT_RATES:
        cur_wc = walk_item(candidate_a_current, False, 0, None)[0] * rate / 1440.0
        cur_p175 = walk_item(candidate_a_current, False, 150, None)[0] * rate / 1440.0
        c_wc = walk_item(candidate_c_budget_elastic, False, 0, None, NAFEZLY_UPWORK_WORK_RPM)[0] * rate / 1440.0
        c_p6 = walk_item(candidate_c_budget_elastic, False, 500, None, NAFEZLY_UPWORK_WORK_RPM)[0] * rate / 1440.0
        print(f"{rate:3d}/day | Cur: wc={cur_wc:5.2f} wc@1.75x={cur_p175:5.2f} | CandC: wc={c_wc:5.2f} wc@6x={c_p6:5.2f}")

    print(f"\n=== 4. {args.days}-DAY DISCRETE-TIME QUEUE SIMULATION (seed={args.seed}, COMPUTED) ===")
    print(f"Includes: diurnal 1.6x/0.4x wave + {args.outage_hours}h outage d15 + {args.throttle_days}d 50% 429 throttle d20..{20 + args.throttle_days - 1}")
    sim_cases = [
        ("Mostaql 200/d @27RPM [Cand-A Current]", candidate_a_current, 200, MOSTAQL_ADMIN_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Mostaql 200/d @27RPM [Cand-B Elastic]", candidate_b_elastic, 200, MOSTAQL_ADMIN_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Mostaql 200/d @27RPM [Cand-C Budget+Elast]", candidate_c_budget_elastic, 200, MOSTAQL_ADMIN_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Mostaql 125/d @27RPM [Cand-A Current]", candidate_a_current, 125, MOSTAQL_ADMIN_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Mostaql 125/d @27RPM [Cand-C Budget+Elast]", candidate_c_budget_elastic, 125, MOSTAQL_ADMIN_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Nafezly  50/d @ 5RPM [Cand-A Current]", candidate_a_current, 50, NAFEZLY_UPWORK_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Nafezly  50/d @ 5RPM [Cand-B Elastic]", candidate_b_elastic, 50, NAFEZLY_UPWORK_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Nafezly  50/d @ 5RPM [Cand-C Budget+Elast]", candidate_c_budget_elastic, 50, NAFEZLY_UPWORK_WORK_RPM, WORST_CASE_EARLY_EXIT_PROB),
        ("Mostaql 200/d @27RPM (50% exit) [Cand-A]", candidate_a_current, 200, MOSTAQL_ADMIN_WORK_RPM, REALISTIC_EARLY_EXIT_PROB),
        ("Mostaql 200/d @27RPM (50% exit) [Cand-C]", candidate_c_budget_elastic, 200, MOSTAQL_ADMIN_WORK_RPM, REALISTIC_EARLY_EXIT_PROB),
    ]
    for label, fn, rate, rpm, exit_prob in sim_cases:
        s = simulate_horizon(
            label, fn, rate, rpm,
            days=args.days,
            outage_hours=args.outage_hours,
            throttle_days=args.throttle_days,
            early_exit_prob=exit_prob,
            seed=args.seed,
        )
        print(
            f"{s.name:44s} | max_due={s.max_due:5d} | "
            f"end_due(d15/d22/end)={s.end_due_d15:4d}/{s.end_due_d22:4d}/{s.end_due_final:4d} | "
            f"max_late={s.max_lateness_ratio:5.1f}x | lanes H/W/C={s.hot_served}/{s.warm_served}/{s.cold_served}"
        )

    print(f"\n=== 5. {args.retention_days}-DAY SQLITE ROW PROJECTION (DERIVED, 200 projects/day) ===")
    unbounded, bounded = project_retention_rows(daily_projects=200, horizon_days=args.retention_days)
    for table in unbounded:
        print(f"{table:20s}: unbounded={unbounded[table]:8,d} rows | bounded_ttl={bounded[table]:8,d} rows")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
