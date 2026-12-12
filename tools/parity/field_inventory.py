#!/usr/bin/env python3
"""Field inventory: dump every scraped column with per-platform fill rates.

Reads the live admin_live.db store and writes docs/parity/field-inventory.md
- a complete catalog of what the pipeline actually persists per platform, with
non-null coverage, distinct counts, and raw samples. Columns that are 100%
empty across every platform are collected into a "possibly missed" section:
prime candidates for data the source sites expose but we do not scrape.

Usage:
  python tools/parity/field_inventory.py [--db PATH] [--out PATH]
"""

from __future__ import annotations

import argparse
import sqlite3
import sys
from datetime import datetime, timezone
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_DB = REPO_ROOT / "apps" / "admin" / ".data" / "admin_live.db"
DEFAULT_OUT = REPO_ROOT / "docs" / "parity" / "field-inventory.md"

# Tables whose rows carry a direct source_id column.
DIRECT_SOURCE_TABLES = [
    "projects", "owners", "project_bidders", "project_bid_observations",
    "performers", "project_snapshots", "lifecycle_events", "user_bids",
    "field_drift_events", "telemetry_events", "admin_work_items",
]

# Tables attributed to a platform through projects.project_id.
VIA_PROJECT_TABLES = ["project_skills", "assets"]

# Tables inspected for existence/shape only - contents may be sensitive or
# are internal plumbing, so samples are never printed for them.
NO_SAMPLE_TABLES = {"app_secrets", "audit_log", "ingestion_outbox",
                    "admin_schema_migrations", "schema_module_migrations"}

SKIP_TABLES = {"sqlite_sequence"} | {
    t for t in ()} | {
    "projects_fts", "projects_fts_config", "projects_fts_content",
    "projects_fts_data", "projects_fts_docsize", "projects_fts_idx",
}

MAX_SAMPLES = 3
SAMPLE_LEN = 60


def trunc(value) -> str:
    if value is None:
        return "NULL"
    s = str(value).replace("\n", " ").strip()
    if len(s) > SAMPLE_LEN:
        s = s[: SAMPLE_LEN - 1] + "…"
    return f"`{s}`"


FIXTURE_SID_SUBQUERY = (
    "select site_project_id from projects where url like '%example.invalid%' "
    "or site_project_id between 900000 and 999999")


def row_filter_for(table: str, cols: list[str]) -> str | None:
    """SQL fragment excluding E2E fixture rows (example.invalid URLs and
    seeded site_project_id 900xxx rows that carry realistic-looking URLs)."""
    if table == "projects":
        return ("url not like '%example.invalid%' "
                "and site_project_id not between 900000 and 999999")
    if table == "owners":
        return "name not like 'Fixture%'"
    if "site_project_id" in cols:
        return f"site_project_id not in ({FIXTURE_SID_SUBQUERY})"
    return None


def column_stats(con: sqlite3.Connection, table: str, source_col: str | None,
                 project_id_col: str | None,
                 row_filter: str | None = None) -> dict[str, dict]:
    """Return {source_id: {col: (nonnull, total, distinct, samples)}}."""
    cols = [r[1] for r in con.execute(f'pragma table_info("{table}")')]
    if not cols:
        return {}
    where = f' where {row_filter}' if row_filter else ""

    # Determine row->source mapping
    if source_col:
        rows = con.execute(
            f'select "{source_col}", count(*) from "{table}"{where} group by 1'
        ).fetchall()
        per_source_total = {s: n for s, n in rows}
        # non-null per column per source via conditional aggregation
        stats: dict[str, dict] = {s: {} for s in per_source_total}
        for col in cols:
            if col == source_col:
                continue
            q = (f'select "{source_col}", count("{col}"), count(distinct "{col}") '
                 f'from "{table}"{where} group by 1')
            for s, nn, d in con.execute(q):
                stats.setdefault(s, {})[col] = [nn, d]
            # samples: top values per source (skip for sensitive tables)
            if table not in NO_SAMPLE_TABLES:
                extra = f' and ({row_filter})' if row_filter else ""
                for s in per_source_total:
                    samp = con.execute(
                        f'select "{col}", count(*) c from "{table}" '
                        f'where "{source_col}"=? and "{col}" is not null{extra} '
                        f'group by "{col}" order by c desc limit ?',
                        (s, MAX_SAMPLES)).fetchall()
                    stats[s].setdefault(col, [0, 0]).append(
                        [v for v, _c in samp])
        return {s: {c: tuple(v) if isinstance(v, list) else v
                    for c, v in d.items()} for s, d in stats.items()}

    if project_id_col:
        # join through projects for source attribution; the join predicate
        # itself excludes fixture projects so their child rows drop out.
        rows = con.execute(
            f'select p.source_id, count(*) from "{table}" t '
            f'join projects p on p.project_id = t."{project_id_col}" '
            f"and p.url not like '%example.invalid%' "
            f'group by 1').fetchall()
        per_source_total = {s: n for s, n in rows}
        stats = {s: {} for s in per_source_total}
        for col in cols:
            if col == project_id_col:
                continue
            q = (f'select p.source_id, count(t."{col}"), count(distinct t."{col}") '
                 f'from "{table}" t join projects p on p.project_id = t."{project_id_col}" '
                 f"and p.url not like '%example.invalid%' "
                 f'group by 1')
            for s, nn, d in con.execute(q):
                stats.setdefault(s, {})[col] = [nn, d]
            if table not in NO_SAMPLE_TABLES:
                for s in per_source_total:
                    samp = con.execute(
                        f'select t."{col}", count(*) c from "{table}" t '
                        f'join projects p on p.project_id = t."{project_id_col}" '
                        f"and p.url not like '%example.invalid%' "
                        f'where p.source_id=? and t."{col}" is not null '
                        f'group by t."{col}" order by c desc limit ?',
                        (s, MAX_SAMPLES)).fetchall()
                    stats[s].setdefault(col, [0, 0]).append([v for v, _c in samp])
        return stats
    return {}


def table_shape(con: sqlite3.Connection, table: str) -> tuple[list[str], str]:
    info = con.execute(f'pragma table_info("{table}")').fetchall()
    return [r[1] for r in info], ", ".join(
        f"{r[1]}:{r[2]}" for r in info)


def render(con: sqlite3.Connection) -> str:
    tables = [r[0] for r in con.execute(
        "select name from sqlite_master where type='table' order by name")]
    sources = [r[0] for r in con.execute(
        "select distinct source_id from projects order by 1")]
    now = datetime.now(timezone.utc).isoformat(timespec="seconds")

    out = [
        "# Field Inventory — everything the pipeline persists",
        "",
        f"Generated: {now} · DB: `apps/admin/.data/admin_live.db`",
        "Regenerate: `python tools/parity/field_inventory.py`",
        "",
        "Fill % = non-null rows / total rows **attributed to that platform** "
        "(direct `source_id`, or via `projects.project_id` join). "
        "Samples show the top raw values actually stored.",
        "",
        "> E2E fixture rows (`example.invalid` URLs, `Fixture%` owners) are "
        "excluded from every count — they are test seeds, not scrape evidence.",
        "",
    ]

    empty_candidates: list[str] = []

    for table in tables:
        if table in SKIP_TABLES or table.startswith("projects_fts"):
            continue
        cols, shape = table_shape(con, table)
        if not cols:
            continue

        has_source = "source_id" in cols
        has_pid = "project_id" in cols
        row_filter = row_filter_for(table, cols)
        where = f' where {row_filter}' if row_filter else ""
        if table in DIRECT_SOURCE_TABLES and has_source:
            stats = column_stats(con, table, "source_id", None, row_filter)
        elif table in VIA_PROJECT_TABLES and has_pid:
            stats = column_stats(con, table, None, "project_id")
        else:
            # internal table: report shape only
            n = con.execute(f'select count(*) from "{table}"').fetchone()[0]
            out += [f"## `{table}` (internal, {n} rows)", "", "```", shape, "```", ""]
            continue

        if has_source:
            totals = dict(con.execute(
                f'select source_id, count(*) from "{table}"{where} group by 1').fetchall())
        else:
            totals = dict(con.execute(
                f'select p.source_id, count(*) from "{table}" t '
                f'join projects p on p.project_id=t.project_id '
                f"and p.url not like '%example.invalid%' group by 1").fetchall())

        out += [f"## `{table}`", ""]
        for s, n in sorted(totals.items()):
            out.append(f"- `{s}`: **{n} rows**")
        out.append("")
        out.append("| column | type | " + " | ".join(f"{s} fill%" for s in sorted(totals)) +
                   " | distinct (max) | samples |")
        out.append("|---|---|" + "---|" * (len(totals) + 2))

        for col in cols:
            if has_source and col == "source_id":
                continue
            if not has_source and col == "project_id":
                # still show it, attribution column
                pass
            cells = []
            dmax = 0
            samples = []
            all_empty = True
            for s in sorted(totals):
                total = totals[s]
                entry = stats.get(s, {}).get(col)
                if entry is None:
                    cells.append("—")
                    continue
                nn, d = entry[0], entry[1]
                samps = entry[2] if len(entry) > 2 else []
                if nn:
                    all_empty = False
                cells.append(f"{100.0*nn/total:.0f}% ({nn}/{total})" if total else "—")
                dmax = max(dmax, d or 0)
                for v in samps:
                    if v not in samples:
                        samples.append(v)
            if all_empty and totals and all(totals.values()):
                empty_candidates.append(f"`{table}.{col}`")
            type_ = next((r[2] for r in con.execute(
                f'pragma table_info("{table}")') if r[1] == col), "?")
            samp_txt = ", ".join(trunc(v) for v in samples[:MAX_SAMPLES]) or "—"
            out.append(f"| `{col}` | {type_} | " + " | ".join(cells) +
                       f" | {dmax} | {samp_txt} |")
        out.append("")

    out += [
        "## Possibly-missed fields (100% empty everywhere)",
        "",
        "Columns with rows present but zero non-null values on every platform —",
        "either dead schema or data the source exposes that we never scrape:",
        "",
    ]
    out += [f"- {c}" for c in empty_candidates] or ["- (none)"]
    out += [
        "",
        "## Known schema gaps (from docs/analysis O-4)",
        "",
        "- `listed_at_utc` / `listed_at_precision` — exact publish timestamp",
        "- `owners.registered_at_utc` — normalized owner registration date",
        "- `proposal_lo` / `proposal_hi` / `proposal_shape` — range bounds",
        "- `client_meta` extraction depth in Mostaql `DetailParser`",
        "- `canonical_skill_id` / `skill_category` skill taxonomy",
        "- `risk_projects` AASE abuse scoring snapshots",
        "",
    ]
    return "\n".join(out)


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--db", type=Path, default=DEFAULT_DB)
    ap.add_argument("--out", type=Path, default=DEFAULT_OUT)
    args = ap.parse_args()
    if not args.db.exists():
        print(f"error: db not found: {args.db}", file=sys.stderr)
        return 2
    con = sqlite3.connect(f"file:{args.db}?mode=ro", uri=True)
    md = render(con)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(md, encoding="utf-8")
    print(f"wrote {args.out} ({len(md.splitlines())} lines)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
