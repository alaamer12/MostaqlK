#!/usr/bin/env python3
"""Export real scraped records as verifiable JSON evidence.

Reads the live admin_live.db store and writes
docs/parity/scraped-data-samples.json - actual project rows (with real
URLs), owner records, bidder records, and complete distinct-value lists for
every enum-like field, so a human can open a project URL and confirm the
stored values match what the site shows.

E2E fixture rows (example.invalid URLs, site_project_id 900xxx, Fixture%
owners) are excluded - they are test seeds, not scrape evidence.

Usage:
  python tools/parity/export_samples.py [--db PATH] [--out PATH]
      [--projects-per-platform 12]
"""

from __future__ import annotations

import argparse
import json
import sqlite3
import sys
from datetime import datetime, timezone
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_DB = REPO_ROOT / "apps" / "admin" / ".data" / "admin_live.db"
DEFAULT_OUT = REPO_ROOT / "docs" / "parity" / "scraped-data-samples.json"

PROJECT_FIELDS = [
    "project_id", "site_project_id", "title", "url", "client_name",
    "client_meta", "publish_time_number", "publish_time_text",
    "proposal_count", "proposal_count_text", "description", "budget",
    "delivery_days", "project_status", "executor_name", "owner_id",
    "enrichment_status", "discovered_at", "enriched_at",
    "project_type", "renewal_period", "enrichment_error",
]

# core v14: is_unread left `projects`; export the computed flag from
# project_read_state (row exists = read) so the evidence shape is unchanged.
PROJECT_IS_UNREAD_EXPR = (
    "CASE WHEN prs.site_project_id IS NULL THEN 1 ELSE 0 END AS is_unread"
)
PROJECT_READ_STATE_JOIN = (
    "LEFT JOIN project_read_state prs "
    "ON prs.source_id = projects.source_id "
    "AND prs.site_project_id = projects.site_project_id"
)

OWNER_FIELDS = [
    "owner_id", "name", "profile_url", "avatar_url", "rating",
    "completed_projects_count", "hiring_rate_percent", "registered_at",
    "open_projects_count", "in_progress_projects_count",
    "ongoing_communications_count", "last_seen_at",
]

BIDDER_FIELDS = [
    "site_project_id", "performer_key", "display_name", "bid_text",
    "bid_amount", "delivered_days", "state", "seen_at",
]

SKILL_FIELDS = ["project_id", "name", "url"]
ASSET_FIELDS = ["asset_id", "project_id", "file_name", "url", "size_text",
                "extension"]


def rows(con: sqlite3.Connection, sql: str, params=()) -> list[dict]:
    cur = con.execute(sql, params)
    cols = [d[0] for d in cur.description]
    return [dict(zip(cols, r)) for r in cur.fetchall()]


def distinct_values(con: sqlite3.Connection, sql: str,
                    params=()) -> list:
    return [r[0] for r in con.execute(sql, params)]


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--db", type=Path, default=DEFAULT_DB)
    ap.add_argument("--out", type=Path, default=DEFAULT_OUT)
    ap.add_argument("--projects-per-platform", type=int, default=12)
    args = ap.parse_args()
    if not args.db.exists():
        print(f"error: db not found: {args.db}", file=sys.stderr)
        return 2

    con = sqlite3.connect(f"file:{args.db}?mode=ro", uri=True)
    now = datetime.now(timezone.utc).isoformat(timespec="seconds")

    # E2E fixtures: example.invalid URLs plus seeded site_project_id 900xxx
    # rows that carry realistic-looking mostaql.com URLs.
    real_where = ("url not like '%example.invalid%' "
                  "and site_project_id not between 900000 and 999999")
    fixture_where = ("url like '%example.invalid%' "
                     "or site_project_id between 900000 and 999999")

    real_projects = (f"select * from projects where {real_where} "
                     "order by discovered_at desc")
    fixture_count = con.execute(
        f"select count(*) from projects where {fixture_where}"
    ).fetchone()[0]

    sources = [r[0] for r in con.execute(
        f"select distinct source_id from projects where {real_where} "
        "order by 1")]

    out = {
        "meta": {
            "generated_at": now,
            "source_db": "apps/admin/.data/admin_live.db",
            "regenerate": "python tools/parity/export_samples.py",
            "fixture_rows_excluded": fixture_count,
            "note": ("Every record below is real scraped data. Open any "
                     "project 'url' to verify the stored fields against "
                     "the live site. NULL means the field is not "
                     "applicable/not yet scraped for that platform - it "
                     "is never stored as a fake zero."),
        },
        "platforms": {},
    }

    for source_id in sources:
        proj_cols = ", ".join(f'"{c}"' for c in PROJECT_FIELDS)
        # core v14: display_name left project_bidders (3NF) — join performers.
        projs = rows(con,
                     f"select {proj_cols}, {PROJECT_IS_UNREAD_EXPR} "
                     f"from projects {PROJECT_READ_STATE_JOIN} "
                     f"where source_id=? and {real_where} "
                     "order by discovered_at desc limit ?",
                     (source_id, args.projects_per_platform))

        # Attach skills + assets for the sampled projects
        pid_set = {p["project_id"] for p in projs}
        skills_by_pid: dict[int, list] = {}
        for s in rows(con,
                      f'select {", ".join(SKILL_FIELDS)} from project_skills '
                      "where project_id in (%s)" %
                      ",".join("?" * len(pid_set)), tuple(pid_set)) \
                if pid_set else []:
            skills_by_pid.setdefault(s["project_id"], []).append(
                {"name": s["name"], "url": s["url"]})
        assets_by_pid: dict[int, list] = {}
        for a in rows(con,
                      f'select {", ".join(ASSET_FIELDS)} from assets '
                      "where project_id in (%s)" %
                      ",".join("?" * len(pid_set)), tuple(pid_set)) \
                if pid_set else []:
            assets_by_pid.setdefault(a["project_id"], []).append(
                {k: a[k] for k in ASSET_FIELDS if k != "project_id"})

        for p in projs:
            p["skills"] = skills_by_pid.get(p["project_id"], [])
            p["assets"] = assets_by_pid.get(p["project_id"], [])

        # Owners referenced by sampled projects + all owners for the platform
        owner_cols = ", ".join(f'"{c}"' for c in OWNER_FIELDS)
        owners = rows(con,
                      f"select {owner_cols} from owners where source_id=? "
                      "and name not like 'Fixture%' order by owner_id",
                      (source_id,))

        # Bidders: real rows for sampled site_project_ids (nafezly only in
        # practice - mostaql exposes no public bidder lists)
        site_ids = tuple(p["site_project_id"] for p in projs)
        bidders = []
        if site_ids:
            # core v14: display_name left project_bidders (3NF) — join performers.
            # Columns are qualified: performer_key exists on both tables.
            bid_cols = ", ".join(
                f'pf."{c}"' if c == "display_name" else f'b."{c}"'
                for c in BIDDER_FIELDS if c != "site_project_id")
            bidders = rows(con,
                           "select b.site_project_id, " + bid_cols +
                           " from project_bidders b "
                           "left join performers pf "
                           "on pf.source_id = b.source_id "
                           "and pf.performer_key = b.performer_key "
                           "where b.source_id=? and b.site_project_id in (%s) "
                           "order by b.seen_at desc limit 25"
                           % ",".join("?" * len(site_ids)),
                           (source_id,) + site_ids)

        # Complete distinct values for every enum-like / taxonomy field
        taxonomies = {
            "project_status": distinct_values(
                con,
                "select distinct project_status from projects "
                f"where source_id=? and {real_where} "
                "and project_status is not null",
                (source_id,)),
            "enrichment_status": distinct_values(
                con,
                "select distinct enrichment_status from projects "
                f"where source_id=? and {real_where}",
                (source_id,)),
            "budget_values": [
                {"value": r[0], "count": r[1]} for r in con.execute(
                    "select budget, count(*) c from projects "
                    f"where source_id=? and {real_where} "
                    "and budget is not null "
                    "group by budget order by c desc", (source_id,))],
            "delivery_days_values": distinct_values(
                con,
                "select distinct delivery_days from projects "
                f"where source_id=? and {real_where} "
                "and delivery_days is not null "
                "order by 1",
                (source_id,)),
            "publish_time_text_patterns": distinct_values(
                con,
                "select distinct publish_time_text from projects "
                f"where source_id=? and {real_where} "
                "and publish_time_text is not null "
                "order by 1 limit 40",
                (source_id,)),
            "proposal_count_text_patterns": distinct_values(
                con,
                "select distinct proposal_count_text from projects "
                f"where source_id=? and {real_where} "
                "and proposal_count_text is not null "
                "order by 1 limit 40",
                (source_id,)),
            "skills_top": rows(con,
                               "select name, count(*) c from project_skills "
                               "t join projects p on p.project_id=t.project_id "
                               "where p.source_id=? "
                               "and p.url not like '%example.invalid%' "
                               "and p.site_project_id not between 900000 and 999999 "
                               "group by name order by c desc limit 50",
                               (source_id,)),
        }

        out["platforms"][source_id] = {
            "project_samples": projs,
            "owners": owners,
            "bidder_samples": bidders,
            "distinct_values": taxonomies,
        }

    con.close()
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(out, ensure_ascii=False, indent=2),
                        encoding="utf-8")
    size = args.out.stat().st_size
    print(f"wrote {args.out} ({size/1024:.0f} KB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
