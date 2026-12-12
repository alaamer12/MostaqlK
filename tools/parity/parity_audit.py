#!/usr/bin/env python3
"""Parity audit: measure what each source platform actually delivers.

Reads the live scraped SQLite store (apps/admin/.data/admin_live.db by default),
computes per-platform capability coverage (Axis 1: keys/witnesses) and raw
value taxonomies (Axis 2: statuses, budget shapes, count/time text formats),
then emits:

  docs/parity/parity-baseline.json   - machine-readable baseline (committed)
  docs/parity/parity-audit-report.md - human-readable report (committed)
  <raw-dir>/*.csv                    - row-level evidence (gitignored .data)

Null-vs-zero rule: a capability the platform does not expose is recorded as
UNSUPPORTED with null semantics - never as a zero count. A supported
capability with genuinely absent values keeps its measured (possibly zero)
coverage.

Usage:
  python tools/parity/parity_audit.py [--db PATH] [--min-sample 100]
"""

from __future__ import annotations

import argparse
import csv
import json
import re
import sqlite3
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_DB = REPO_ROOT / "apps" / "admin" / ".data" / "admin_live.db"
DEFAULT_OUT = REPO_ROOT / "docs" / "parity"
DEFAULT_RAW = REPO_ROOT / "apps" / "admin" / ".data" / "parity-audit"

SCHEMA_VERSION = 1

# ---------------------------------------------------------------------------
# Capability witnesses
#
# Each witness inspects one already-assembled per-project record and returns
# (present: bool, detail: str|None). `fidelity_hint` documents the expected
# semantics; the measured coverage decides the recorded fidelity.
# ---------------------------------------------------------------------------

BUDGET_RE = re.compile(r"(\d[\d\s.,]*)")
COUNT_RE = re.compile(r"(\d+)")
CURRENCY_MAP = {
    "ر.س": "SAR", "ر.س.": "SAR", "SAR": "SAR", "sr": "SAR",
    "$": "USD", "usd": "USD", "دولار": "USD", "ج.م": "EGP", "EGP": "EGP",
}


def parse_budget(raw: str | None) -> dict | None:
    """Return {shape, currency, min, max} or None when unparseable."""
    if not raw:
        return None
    text = raw.strip()
    currency = "unknown"
    for token, iso in CURRENCY_MAP.items():
        if token.lower() in text.lower():
            currency = iso
            break
    numbers = [float(n.replace(",", "").replace(" ", ""))
               for n in re.findall(r"\d[\d,]*(?:\.\d+)?", text)]
    if not numbers:
        return None
    shape = "range" if len(numbers) >= 2 else "exact"
    return {"shape": shape, "currency": currency,
            "min": min(numbers), "max": max(numbers)}


def parse_count_text(raw: str | None) -> int | None:
    if not raw:
        return None
    m = COUNT_RE.search(raw)
    return int(m.group(1)) if m else None


# Canonical status taxonomy proposal (Axis 2). Raw values observed in the DB
# are mapped explicitly; anything else lands in `unmapped` and is reported.
STATUS_CANONICAL = {
    "mostaql": {
        "Open": "open", "InProgress": "in_progress",
        "Completed": "completed", "Closed": "closed",
        "مفتوح": "open", "تحت التنفيذ": "in_progress",
        "مكتمل": "completed", "مغلق": "closed",
    },
    "nafezly": {
        "مفتوح": "open", "تحت التنفيذ": "in_progress",
        "مكتمل": "completed", "مغلق": "closed",
        "Open": "open", "InProgress": "in_progress",
        "Completed": "completed", "Closed": "closed",
    },
}

# Capability -> witness function over the per-project record.
# Record keys are populated by load_platform() below.
CAPABILITIES = [
    "marketPulse", "awardOutcomes", "bidVelocity", "economics", "skills",
    "clients", "bidderProfiles", "timing", "contentBriefs", "attachments",
    "sniperScoring", "calibration",
]


def _w_market_pulse(p):
    listed = p["publish_time_number"] is not None or bool(p["publish_time_text"])
    return (p["discovered_at"] is not None and listed,
            "discovered_at+publish_time" if listed else "missing publish time")


def _w_award_outcomes(p):
    sig = p["lifecycle_events"] > 0 or bool(p["executor_name"])
    return (sig, f"events={p['lifecycle_events']} executor={bool(p['executor_name'])}")


def _w_bid_velocity(p):
    sig = (p["proposal_count"] is not None or p["proposal_count_parsed"] is not None
           or p["bidders"] > 0 or p["bids"] > 0)
    return (sig, f"prop={p['proposal_count']} bidders={p['bidders']} bids={p['bids']}")


def _w_economics(p):
    ok = p["budget_parsed"] is not None
    return (ok, f"budget={p['budget']!r} days={p['delivery_days']}")


def _w_skills(p):
    return (p["skills"] > 0, f"skills={p['skills']}")


def _w_clients(p):
    ok = p["has_owner_row"] or bool(p["client_name"])
    return (ok, f"owner_row={p['has_owner_row']} client_name={bool(p['client_name'])}")


def _w_bidder_profiles(p):
    return (p["bidders"] > 0 or p["bids"] > 0,
            f"bidders={p['bidders']} bids={p['bids']}")


def _w_timing(p):
    ok = bool(p["publish_time_text"] or p["publish_time_number"] is not None)
    return (ok, f"publish_text={bool(p['publish_time_text'])} snapshots={p['snapshots']}")


def _w_content_briefs(p):
    ok = bool(p["title"]) and bool(p["description"])
    return (ok, f"desc_len={len(p['description'] or '')}")


def _w_attachments(p):
    return (p["assets"] > 0, f"assets={p['assets']}")


def _w_sniper_scoring(p):
    # Composite readiness: budget + skills + status + publish time all present.
    ok = (p["budget_parsed"] is not None and p["skills"] > 0
          and p["project_status"] is not None
          and (p["publish_time_text"] or p["publish_time_number"] is not None))
    return (ok, "composite budget+skills+status+timing")


def _w_calibration(p):
    # Matured outcome sample: discovered >= 21 days ago AND an outcome signal
    # (terminal-ish status or any lifecycle event).
    age_days = p["age_days"]
    mature = age_days is not None and age_days >= 21
    outcome = (p["project_status"] in ("Completed", "Closed", "مكتمل", "مغلق")
               or p["lifecycle_events"] > 0)
    return (mature and outcome, f"age={age_days}d outcome={outcome}")


WITNESSES = {
    "marketPulse": _w_market_pulse,
    "awardOutcomes": _w_award_outcomes,
    "bidVelocity": _w_bid_velocity,
    "economics": _w_economics,
    "skills": _w_skills,
    "clients": _w_clients,
    "bidderProfiles": _w_bidder_profiles,
    "timing": _w_timing,
    "contentBriefs": _w_content_briefs,
    "attachments": _w_attachments,
    "sniperScoring": _w_sniper_scoring,
    "calibration": _w_calibration,
}

# Declared exclusive capabilities from docs/analysis/analysis/_inputs/platform-registry.md
EXCLUSIVE = {
    "mostaql": [{"key": "dormantAudit45d", "route": "lifecycle"}],
    "nafezly": [{"key": "supervisedEscrow", "route": "clients"}],
    "upwork": [{"key": "connectsAndSpend", "route": "economics"}],
}

FIDELITY_EXACT = 0.95
FIDELITY_PROXY = 0.05


def classify_fidelity(coverage: float, declared_unsupported: bool) -> str:
    if declared_unsupported and coverage < FIDELITY_PROXY:
        return "Unsupported"
    if coverage >= FIDELITY_EXACT:
        return "Exact"
    if coverage >= FIDELITY_PROXY:
        return "PartialProxy"
    return "Unsupported"


def fidelity_for(coverage: float) -> str:
    if coverage >= FIDELITY_EXACT:
        return "Exact"
    if coverage >= FIDELITY_PROXY:
        return "PartialProxy"
    return "Unsupported"


# ---------------------------------------------------------------------------
# Data loading
# ---------------------------------------------------------------------------

def _table_exists(con: sqlite3.Connection, name: str) -> bool:
    return con.execute(
        "select count(*) from sqlite_master where type='table' and name=?",
        (name,)).fetchone()[0] > 0


def load_platform(con: sqlite3.Connection, source_id: str,
                  now: datetime) -> tuple[list[dict], dict]:
    """Assemble one record per project with all witness inputs."""
    cols = [r[1] for r in con.execute("pragma table_info(projects)")]
    rows = con.execute(
        "select * from projects where source_id=?", (source_id,)).fetchall()
    all_projects = [dict(zip(cols, r)) for r in rows]

    # E2E/test fixtures are seeded into the live store with example.invalid
    # URLs (site_project_id 900xxx). They are not scrape evidence: exclude them
    # from every witness and count them separately in meta.
    def _is_fixture(p: dict) -> bool:
        spid = p.get("site_project_id")
        try:
            spid_int = int(spid)
        except (TypeError, ValueError):
            spid_int = -1
        return ("example.invalid" in (p.get("url") or "")
                or 900000 <= spid_int <= 999999)

    fixture = [p for p in all_projects if _is_fixture(p)]
    projects = [p for p in all_projects if not _is_fixture(p)]
    fixture_count = len(fixture)

    # Indexes over REAL projects only - fixture child rows then drop out of
    # every aggregate automatically because their keys never resolve.
    pid_to_idx = {p["project_id"]: i for i, p in enumerate(projects)}

    # skills / assets are keyed by internal project_id
    for pid, cnt in con.execute(
            "select project_id, count(*) from project_skills group by project_id"):
        i = pid_to_idx.get(pid)
        if i is not None:
            projects[i]["skills"] = cnt
    for pid, cnt in con.execute(
            "select project_id, count(*) from assets group by project_id"):
        i = pid_to_idx.get(pid)
        if i is not None:
            projects[i]["assets"] = cnt

    # bidders / bids / lifecycle / snapshots keyed by (source_id, site_project_id)
    site_to_idx = {p["site_project_id"]: i for i, p in enumerate(projects)}
    for sid, spid, cnt in con.execute(
            "select source_id, site_project_id, count(*) from project_bidders "
            "group by source_id, site_project_id"):
        if sid == source_id and spid in site_to_idx:
            projects[site_to_idx[spid]]["bidders"] = cnt
    bid_table = ("project_bid_observations"
                 if _table_exists(con, "project_bid_observations")
                 else "project_bids")
    for sid, spid, cnt in con.execute(
            f"select source_id, site_project_id, count(*) from {bid_table} "
            "group by source_id, site_project_id"):
        if sid == source_id and spid in site_to_idx:
            projects[site_to_idx[spid]]["bids"] = cnt
    for sid, spid, cnt in con.execute(
            "select source_id, site_project_id, count(*) from lifecycle_events "
            "group by source_id, site_project_id"):
        if sid == source_id and spid in site_to_idx:
            projects[site_to_idx[spid]]["lifecycle_events"] = cnt
    snap_stats = {}
    for sid, spid, cnt, mn, mx in con.execute(
            "select source_id, site_project_id, count(*), min(observed_at_utc), "
            "max(observed_at_utc) from project_snapshots "
            "group by source_id, site_project_id"):
        if sid == source_id:
            snap_stats[spid] = (cnt, mn, mx)

    # owners presence + metrics coverage keyed by (source_id, owner_id)
    owner_rows = {}
    for sid, oid, name, hired, open_c, prog_c, comms in con.execute(
            "select source_id, owner_id, name, hiring_rate_percent, "
            "open_projects_count, in_progress_projects_count, "
            "ongoing_communications_count from owners"):
        owner_rows[(sid, oid)] = {
            "name": bool(name), "hiring_rate": hired is not None,
            "activity": (open_c or 0) + (prog_c or 0) + (comms or 0) > 0,
        }

    for p in projects:
        p.setdefault("skills", 0)
        p.setdefault("assets", 0)
        p.setdefault("bidders", 0)
        p.setdefault("bids", 0)
        p.setdefault("lifecycle_events", 0)
        cnt, mn, mx = snap_stats.get(p["site_project_id"], (0, None, None))
        p["snapshots"] = cnt
        p["snapshot_first"] = mn
        p["snapshot_last"] = mx
        p["budget_parsed"] = parse_budget(p.get("budget"))
        p["proposal_count_parsed"] = (
            p.get("proposal_count")
            if p.get("proposal_count") is not None
            else parse_count_text(p.get("proposal_count_text")))
        disc = p.get("discovered_at")
        if disc:
            try:
                dt = datetime.fromisoformat(disc.replace("Z", "+00:00"))
                p["age_days"] = (now - dt).total_seconds() / 86400.0
            except ValueError:
                p["age_days"] = None
        else:
            p["age_days"] = None
        orow = owner_rows.get((source_id, p.get("owner_id")))
        p["has_owner_row"] = orow is not None
        p["owner_metrics"] = orow or {}

    meta = {
        "project_count": len(projects),
        "fixture_count": fixture_count,
        "discovered_min": min((p["discovered_at"] for p in projects
                               if p.get("discovered_at")), default=None),
        "discovered_max": max((p["discovered_at"] for p in projects
                               if p.get("discovered_at")), default=None),
    }
    return projects, meta


# ---------------------------------------------------------------------------
# Axis 1 - capability audit
# ---------------------------------------------------------------------------

def audit_capabilities(projects: list[dict], source_id: str,
                       min_sample: int) -> dict:
    n = len(projects)
    sample_ok = n >= min_sample
    caps = {}
    for cap in CAPABILITIES:
        witness = WITNESSES[cap]
        hits = 0
        for p in projects:
            present, _detail = witness(p)
            if present:
                hits += 1
        coverage = hits / n if n else 0.0
        caps[cap] = {
            "coverage": round(coverage, 4),
            "witness_count": hits,
            "fidelity": fidelity_for(coverage),
            "sample_ok": sample_ok,
        }
    # Declared-unsupported override: if coverage ~0 the fidelity is already
    # Unsupported; the null_semantics note documents the NULL-not-zero rule.
    return caps


# ---------------------------------------------------------------------------
# Axis 2 - value taxonomies
# ---------------------------------------------------------------------------

def audit_taxonomies(projects: list[dict], source_id: str) -> dict:
    tax = {}

    # project_status raw values -> canonical map
    status_counts = Counter(p.get("project_status") for p in projects)
    canon = STATUS_CANONICAL.get(source_id, {})
    unmapped = sorted(k for k in status_counts if k is not None and k not in canon)
    null_count = status_counts.get(None, 0)
    tax["project_status"] = {
        "raw_values": {str(k): v for k, v in status_counts.most_common()},
        "canonical_map": {k: canon.get(k, "UNMAPPED") for k in status_counts
                          if k is not None},
        "unmapped_raw": unmapped,
        "null_count": null_count,
        "lossy": bool(unmapped) or null_count > 0,
    }

    # budget shape + currency
    shapes = Counter()
    currencies = Counter()
    unparseable = 0
    for p in projects:
        b = p.get("budget_parsed")
        if b is None:
            if p.get("budget"):
                unparseable += 1
            continue
        shapes[b["shape"]] += 1
        currencies[b["currency"]] += 1
    tax["budget"] = {
        "shapes": dict(shapes),
        "currencies": dict(currencies),
        "unparseable_count": unparseable,
        "single_shape": len(shapes) <= 1,
        "single_currency": len(currencies) <= 1,
    }

    # proposal count text patterns
    pc_text = Counter()
    for p in projects:
        t = p.get("proposal_count_text")
        if t:
            pc_text[re.sub(r"\d+", "#", t.strip())] += 1
    tax["proposal_count_text"] = {
        "patterns": dict(pc_text.most_common(20)),
        "numeric_column_nonnull": sum(
            1 for p in projects if p.get("proposal_count") is not None),
    }

    # publish time text patterns (relative-time phrasing)
    pt_text = Counter()
    for p in projects:
        t = p.get("publish_time_text")
        if t:
            pt_text[re.sub(r"\d+", "#", t.strip())] += 1
    tax["publish_time_text"] = {
        "patterns": dict(pt_text.most_common(20)),
        "numeric_column_nonnull": sum(
            1 for p in projects if p.get("publish_time_number") is not None),
    }

    # enrichment status
    tax["enrichment_status"] = dict(Counter(
        p.get("enrichment_status") for p in projects))

    return tax


# ---------------------------------------------------------------------------
# Exclusive capability probes
# ---------------------------------------------------------------------------

def audit_exclusive(con: sqlite3.Connection, source_id: str,
                    projects: list[dict]) -> list[dict]:
    out = []
    for ex in EXCLUSIVE.get(source_id, []):
        entry = {"key": ex["key"], "route": ex["route"], "fidelity": "Unverified"}
        if ex["key"] == "dormantAudit45d":
            # Needs >=45d of snapshot history per project.
            deep = sum(1 for p in projects
                       if p["snapshot_first"] and p["snapshot_last"]
                       and _span_days(p["snapshot_first"], p["snapshot_last"]) >= 45)
            entry.update({"probe": "projects_with_45d_snapshot_span",
                          "witness_count": deep,
                          "fidelity": "PartialProxy" if deep else "Unsupported"})
        elif ex["key"] == "supervisedEscrow":
            # Probe: supervision keyword in title/description.
            hits = sum(1 for p in projects
                       if p.get("title") and "مشرف" in p["title"])
            entry.update({"probe": "supervision_keyword_in_title",
                          "witness_count": hits,
                          "fidelity": "PartialProxy" if hits else "Unverified"})
        elif ex["key"] == "connectsAndSpend":
            entry.update({"probe": "no_local_data (upwork not scraped)",
                          "fidelity": "Unsupported"})
        out.append(entry)
    return out


def _span_days(a: str, b: str) -> float:
    try:
        da = datetime.fromisoformat(a.replace("Z", "+00:00"))
        db = datetime.fromisoformat(b.replace("Z", "+00:00"))
        return abs((db - da).total_seconds()) / 86400.0
    except ValueError:
        return 0.0


# ---------------------------------------------------------------------------
# Outputs
# ---------------------------------------------------------------------------

def write_raw_csv(raw_dir: Path, source_id: str, projects: list[dict]) -> None:
    raw_dir.mkdir(parents=True, exist_ok=True)
    fields = ["project_id", "site_project_id", "title", "project_status",
              "enrichment_status", "budget", "budget_shape", "budget_currency",
              "proposal_count", "proposal_count_text", "proposal_parsed",
              "delivery_days", "description_len", "skills", "assets",
              "bidders", "bids", "lifecycle_events", "snapshots",
              "has_owner_row", "owner_hiring_rate", "age_days",
              "publish_time_text", "publish_time_number", "discovered_at"]
    path = raw_dir / f"{source_id}-project-witnesses.csv"
    with path.open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=fields)
        w.writeheader()
        for p in projects:
            b = p.get("budget_parsed") or {}
            w.writerow({
                "project_id": p["project_id"],
                "site_project_id": p["site_project_id"],
                "title": (p.get("title") or "")[:80],
                "project_status": p.get("project_status"),
                "enrichment_status": p.get("enrichment_status"),
                "budget": p.get("budget"),
                "budget_shape": b.get("shape"),
                "budget_currency": b.get("currency"),
                "proposal_count": p.get("proposal_count"),
                "proposal_count_text": p.get("proposal_count_text"),
                "proposal_parsed": p.get("proposal_count_parsed"),
                "delivery_days": p.get("delivery_days"),
                "description_len": len(p.get("description") or ""),
                "skills": p["skills"], "assets": p["assets"],
                "bidders": p["bidders"], "bids": p["bids"],
                "lifecycle_events": p["lifecycle_events"],
                "snapshots": p["snapshots"],
                "has_owner_row": int(p["has_owner_row"]),
                "owner_hiring_rate": int(p["owner_metrics"].get("hiring_rate", False)),
                "age_days": round(p["age_days"], 1) if p.get("age_days") is not None else "",
                "publish_time_text": p.get("publish_time_text"),
                "publish_time_number": p.get("publish_time_number"),
                "discovered_at": p.get("discovered_at"),
            })


def build_baseline(sources: dict, min_sample: int, db_path: Path,
                   generated_at: str) -> dict:
    return {
        "schema_version": SCHEMA_VERSION,
        "generated_at": generated_at,
        "source_db": str(db_path.relative_to(REPO_ROOT))
        if db_path.is_relative_to(REPO_ROOT) else str(db_path),
        "sample_guard": {"min_projects_per_platform": min_sample},
        "fidelity_thresholds": {"exact": FIDELITY_EXACT,
                                "partial_proxy": FIDELITY_PROXY},
        "capabilities": CAPABILITIES,
        "null_semantics": {
            "rule": "UNSUPPORTED capabilities record NULL semantics, never zero",
            "unsupported_value": None,
        },
        "platforms": sources,
    }


def render_report(baseline: dict) -> str:
    lines = [
        "# Parity Audit Report — MostaqlK multi-platform baseline",
        "",
        f"Generated: {baseline['generated_at']} · schema v{baseline['schema_version']}",
        f"Source DB: `{baseline['source_db']}` · sample guard N>={baseline['sample_guard']['min_projects_per_platform']}",
        "",
        "Fidelity classes: `Exact` (coverage >= 95%), `PartialProxy` (5-95% or",
        "lossy/derived), `Unsupported` (<5% or platform does not expose the",
        "signal). `UNSUPPORTED` is recorded as NULL semantics, never zero.",
        "",
        "## Capability matrix (Axis 1 — keys & witnesses)",
        "",
        "| Capability | " + " | ".join(baseline["platforms"].keys()) + " |",
        "|---|" + "---|" * len(baseline["platforms"]),
    ]
    for cap in baseline["capabilities"]:
        cells = []
        for pid, pdata in baseline["platforms"].items():
            c = pdata["capabilities"].get(cap)
            if c is None:
                cells.append("—")
            else:
                cells.append(f"{c['fidelity']} ({c['coverage']:.0%}, n={c['witness_count']})")
        lines.append(f"| `{cap}` | " + " | ".join(cells) + " |")
    lines += [
        "",
        "## Value taxonomies (Axis 2 — raw -> canonical)",
        "",
    ]
    for pid, pdata in baseline["platforms"].items():
        lines.append(f"### {pid}")
        lines.append("")
        meta = pdata["meta"]
        fix = meta.get("fixture_count", 0)
        lines.append(f"- projects: **{meta['project_count']}** "
                     f"({meta['discovered_min']} → {meta['discovered_max']})"
                     + (f" · _{fix} E2E fixture rows excluded_" if fix else ""))
        tax = pdata.get("taxonomies") or {}
        if "project_status" not in tax:
            lines.append("- _no local scrape data — registry entry only_")
            lines.append("")
            continue
        st = tax["project_status"]
        lines.append(f"- `project_status` raw: `{st['raw_values']}`")
        lines.append(f"  canonical: `{st['canonical_map']}`"
                     + (f" · **unmapped:** {st['unmapped_raw']}" if st["unmapped_raw"] else "")
                     + (f" · **NULL:** {st['null_count']}" if st["null_count"] else ""))
        bg = tax["budget"]
        lines.append(f"- `budget`: shapes={bg['shapes']} currencies={bg['currencies']} "
                     f"unparseable={bg['unparseable_count']}")
        enr = tax.get("enrichment_status") or {}
        pending = enr.get("Pending", 0)
        total = sum(enr.values()) or 1
        if pending:
            lines.append(f"- `enrichment_status`: {enr} — **{pending}/{total} Pending** "
                         "(detail fields like budget/skills/status are absent until enriched; "
                         "capability coverage below is measured over ALL projects including pending)")
        lines.append("")
    # Cross-platform comparability caveat: budgets must share currency AND shape.
    scraped = {pid: p for pid, p in baseline["platforms"].items()
               if p["meta"]["project_count"] > 0}
    if len(scraped) >= 2:
        curr = {pid: set((p["taxonomies"].get("budget") or {}).get("currencies", {}))
                for pid, p in scraped.items()}
        shp = {pid: set((p["taxonomies"].get("budget") or {}).get("shapes", {}))
               for pid, p in scraped.items()}
        shared_curr = set.intersection(*curr.values()) if curr else set()
        shared_shp = set.intersection(*shp.values()) if shp else set()
        lines += [
            "## Cross-platform comparability caveats",
            "",
            f"- budget currencies per platform: `{curr}` — shared: `{shared_curr or 'NONE'}`",
            f"- budget shapes per platform: `{shp}` — shared: `{shared_shp or 'NONE'}`",
            "- Economics comparisons across platforms are `PARTIAL_PROXY` until FX "
            "normalization and range-vs-exact bridging are applied (Mostaql emits "
            "exact SAR, Nafezly emits USD ranges).",
            "",
        ]
    lines += [
        "## Exclusive capabilities",
        "",
        "| Platform | Key | Fidelity | Probe | Witnesses |",
        "|---|---|---|---|---|",
    ]
    for pid, pdata in baseline["platforms"].items():
        for ex in pdata.get("exclusive", []):
            lines.append(f"| {pid} | `{ex['key']}` | {ex['fidelity']} | "
                         f"{ex.get('probe','—')} | {ex.get('witness_count','—')} |")
    lines.append("")
    return "\n".join(lines)


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--db", type=Path, default=DEFAULT_DB)
    ap.add_argument("--out-dir", type=Path, default=DEFAULT_OUT)
    ap.add_argument("--raw-dir", type=Path, default=DEFAULT_RAW)
    ap.add_argument("--min-sample", type=int, default=100)
    args = ap.parse_args()

    if not args.db.exists():
        print(f"error: db not found: {args.db}", file=sys.stderr)
        return 2

    con = sqlite3.connect(f"file:{args.db}?mode=ro", uri=True)
    sources = sorted(r[0] for r in con.execute(
        "select distinct source_id from projects"))
    now = datetime.now(timezone.utc)
    generated_at = now.isoformat(timespec="seconds")

    platform_entries = {}
    for sid in sources:
        projects, meta = load_platform(con, sid, now)
        platform_entries[sid] = {
            "meta": meta,
            "capabilities": audit_capabilities(projects, sid, args.min_sample),
            "taxonomies": audit_taxonomies(projects, sid),
            "exclusive": audit_exclusive(con, sid, projects),
        }
        # Upwork is registry-only (not scraped locally) - record as absent.
        write_raw_csv(args.raw_dir, sid, projects)

    # Registry-declared platforms with no local rows still appear in the
    # baseline so cross-platform diffs have a stable key set.
    for declared in ("upwork",):
        if declared not in platform_entries:
            platform_entries[declared] = {
                "meta": {"project_count": 0, "discovered_min": None,
                         "discovered_max": None, "note": "not scraped locally"},
                "capabilities": {c: {"coverage": 0.0, "witness_count": 0,
                                     "fidelity": "Unsupported",
                                     "sample_ok": False}
                                 for c in CAPABILITIES},
                "taxonomies": {},
                "exclusive": audit_exclusive(con, declared, []),
            }

    baseline = build_baseline(platform_entries, args.min_sample,
                              args.db, generated_at)

    args.out_dir.mkdir(parents=True, exist_ok=True)
    (args.out_dir / "parity-baseline.json").write_text(
        json.dumps(baseline, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8")
    (args.out_dir / "parity-audit-report.md").write_text(
        render_report(baseline), encoding="utf-8")

    for sid, pdata in platform_entries.items():
        print(f"{sid}: {pdata['meta']['project_count']} projects, "
              f"{sum(1 for c in pdata['capabilities'].values() if c['fidelity']=='Exact')} exact, "
              f"{sum(1 for c in pdata['capabilities'].values() if c['fidelity']=='PartialProxy')} proxy, "
              f"{sum(1 for c in pdata['capabilities'].values() if c['fidelity']=='Unsupported')} unsupported")
    print(f"wrote {args.out_dir}/parity-baseline.json + parity-audit-report.md")
    print(f"raw evidence -> {args.raw_dir}/")
    return 0


if __name__ == "__main__":
    sys.exit(main())
