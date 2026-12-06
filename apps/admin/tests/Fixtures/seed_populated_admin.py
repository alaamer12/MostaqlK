#!/usr/bin/env python3
"""Seed the isolated Admin SQLite store with deterministic populated rows across all tables.

The script only touches the fixed synthetic Mostaql id range below. It never reads or
modifies a user database outside the target path passed on the command line.
"""

from __future__ import annotations

import json
import sqlite3
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

SOURCE = "mostaql"
FIRST_SITE_ID = 900_001
PROJECT_COUNT = 120
FIRST_OWNER_ID = 800_001
OWNER_COUNT = 12
SKILL_CATALOG = (
    "AI / LLM & RAG",
    ".NET / Blazor",
    "n8n / Automation",
    "UI / UX",
    "Python / Scraping",
    "PostgreSQL / DuckDB",
)
BUDGETS = (80, 150, 300, 450, 750, 1_200, 2_500)


def utc(value: datetime) -> str:
    return value.astimezone(timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


def clear_synthetic(connection: sqlite3.Connection) -> None:
    max_site_id = FIRST_SITE_ID + PROJECT_COUNT - 1
    connection.execute(
        "DELETE FROM admin_work_items WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM lifecycle_events WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM project_snapshots WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM admin_project_state WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM project_bidders WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM project_bids WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM user_bids WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM assets WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM project_skills WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM projects_fts WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM discovery_backlog WHERE source_id = ? AND project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
        (SOURCE, SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
        (SOURCE, FIRST_SITE_ID, max_site_id),
    )
    connection.execute(
        "DELETE FROM performers WHERE source_id = ? AND performer_key LIKE 'performer-%';",
        (SOURCE,),
    )
    connection.execute(
        "DELETE FROM telemetry_events WHERE source_id = ? AND event_type = 'enrichment_http' AND payload_json LIKE '%\"synthetic\":true%';",
        (SOURCE,),
    )


def seed(database: Path, clear_only: bool = False) -> None:
    if not database.is_file():
        raise SystemExit(f"Admin database does not exist: {database}")

    now = datetime.now(timezone.utc).replace(microsecond=0)
    connection = sqlite3.connect(database, timeout=30)
    try:
        connection.execute("PRAGMA foreign_keys = ON;")
        connection.execute("PRAGMA busy_timeout = 30000;")
        connection.execute("BEGIN IMMEDIATE;")

        clear_synthetic(connection)

        if clear_only:
            connection.execute(
                "DELETE FROM owners WHERE source_id = ? AND owner_id BETWEEN ? AND ?;",
                (SOURCE, FIRST_OWNER_ID, FIRST_OWNER_ID + OWNER_COUNT - 1),
            )
            connection.execute("DELETE FROM user_profile_tags WHERE source_id = ?;", (SOURCE,))
            connection.execute("DELETE FROM user_profile WHERE source_id = ?;", (SOURCE,))
            connection.execute("DELETE FROM profile_snapshots WHERE source_id = ?;", (SOURCE,))
            connection.execute("DELETE FROM admin_source_state WHERE source_id = ?;", (SOURCE,))
            connection.commit()
            return

        # 1. Owners (12 owners distributed so segments span One-off, Repeat, Regular, Whale)
        for owner_offset in range(OWNER_COUNT):
            owner_id = FIRST_OWNER_ID + owner_offset
            connection.execute(
                """
                INSERT INTO owners
                    (owner_id, source_id, name, profile_url, avatar_url, rating,
                     completed_projects_count, hiring_rate_percent, registered_at,
                     open_projects_count, in_progress_projects_count,
                     ongoing_communications_count, last_seen_at)
                VALUES (?, ?, ?, ?, NULL, ?, ?, ?, ?, ?, ?, ?, ?)
                ON CONFLICT(source_id, owner_id) DO UPDATE SET
                    name = excluded.name,
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    hiring_rate_percent = excluded.hiring_rate_percent,
                    last_seen_at = excluded.last_seen_at;
                """,
                (
                    owner_id,
                    SOURCE,
                    f"Fixture Owner {owner_offset + 1}",
                    f"https://example.invalid/owner/{owner_offset + 1}",
                    round(4.2 + (owner_offset % 8) * 0.1, 1),
                    12 + owner_offset * 5,
                    round(55.0 + (owner_offset % 6) * 7.5, 1),
                    utc(now - timedelta(days=180 + owner_offset * 15)),
                    2 + (owner_offset % 3),
                    1 + (owner_offset % 2),
                    3 + (owner_offset % 4),
                    utc(now),
                ),
            )

        # Owner distribution across projects:
        # owners 0..1 -> Whale (10+), owners 2..3 -> Regular (5-9),
        # owners 4..7 -> Repeat (2-4), owners 8..11 -> One-off / Repeat
        base_assignments = (
            [0] * 15 + [1] * 12 + [2] * 8 + [3] * 7 +
            [4] * 3 + [5] * 3 + [6] * 3 + [7] * 3 +
            [8] * 2 + [9] * 2 + [10] * 1 + [11] * 1
        )
        owner_assignments: list[int] = [base_assignments[i % len(base_assignments)] for i in range(PROJECT_COUNT)]

        # 2. Projects, skills (with overlapping pairs for co-occurrence), assets, snapshots, lifecycle_events
        skill_pairs = [
            ("AI / LLM & RAG", "Python / Scraping"),
            ("AI / LLM & RAG", ".NET / Blazor"),
            (".NET / Blazor", "PostgreSQL / DuckDB"),
            ("n8n / Automation", "AI / LLM & RAG"),
            ("UI / UX", ".NET / Blazor"),
            ("Python / Scraping", "PostgreSQL / DuckDB"),
        ]

        peak_hours = (9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 10, 12, 14, 16, 18, 2, 5)
        for index in range(PROJECT_COUNT):
            site_id = FIRST_SITE_ID + index
            discovered = now - timedelta(days=index % 42, hours=(now.hour - peak_hours[index % len(peak_hours)]) % 24, minutes=(index * 11) % 60)
            enriched = discovered + timedelta(minutes=8)
            budget = BUDGETS[index % len(BUDGETS)]
            owner_id = FIRST_OWNER_ID + owner_assignments[index]
            word_count = (24, 64, 180, 420)[index % 4]
            description = " ".join(["fixture"] * word_count)

            # Diverse realistic lifecycle outcomes
            if index % 5 == 0:
                status = "Completed"
            elif index % 3 == 0:
                status = "InProgress"
            elif index % 7 == 0:
                status = "Closed"
            else:
                status = "Open"

            # Vary proposal density per primary skill so Opportunity Matrix separates Blue / Balanced / Red Ocean
            base_proposals = 4 + (index % 6) * 4 if (index % 2 == 0) else 22 + (index % 5) * 6
            proposals = base_proposals + (index % 3)

            connection.execute(
                """
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, client_name,
                     publish_time_number, publish_time_text, proposal_count,
                     proposal_count_text, description, budget, delivery_days,
                     project_status, owner_id, is_unread, enrichment_status,
                     discovered_at, enriched_at)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'Enriched', ?, ?);
                """,
                (
                    site_id,
                    SOURCE,
                    site_id,
                    f"Fixture project {index + 1:02d}",
                    f"https://example.invalid/projects/{site_id}",
                    f"Fixture Owner {owner_assignments[index] + 1}",
                    5,
                    "5 minutes ago",
                    proposals,
                    f"{proposals} offers",
                    description,
                    f"{budget} ر.س",
                    (3, 7, 14, 21, 30)[index % 5],
                    status,
                    owner_id,
                    index % 2,
                    utc(discovered),
                    utc(enriched),
                ),
            )

            pair = skill_pairs[index % len(skill_pairs)]
            project_skills = list(pair)
            if index % 4 == 0:
                extra = SKILL_CATALOG[(index + 2) % len(SKILL_CATALOG)]
                if extra not in project_skills:
                    project_skills.append(extra)

            connection.execute(
                "INSERT INTO projects_fts (project_id, title, description, skills) VALUES (?, ?, ?, ?);",
                (site_id, f"Fixture project {index + 1:02d}", description, " ".join(project_skills)),
            )
            for skill in project_skills:
                connection.execute(
                    "INSERT INTO project_skills (project_id, name, url) VALUES (?, ?, NULL);",
                    (site_id, skill),
                )

            if index % 3 == 0:
                connection.execute(
                    "INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth) VALUES (?, ?, ?, ?, 'pdf', 0);",
                    (site_id, f"fixture-{site_id}.pdf", f"https://example.invalid/assets/{site_id}.pdf", 50_000 + index),
                )
            elif index % 4 == 1:
                connection.execute(
                    "INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth) VALUES (?, ?, ?, ?, 'png', 0);",
                    (site_id, f"fixture-{site_id}.png", f"https://example.invalid/assets/{site_id}.png", 80_000 + index),
                )
            elif index % 5 == 2:
                connection.execute(
                    "INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth) VALUES (?, ?, ?, ?, 'zip', 0);",
                    (site_id, f"fixture-{site_id}.zip", f"https://example.invalid/assets/{site_id}.zip", 120_000 + index),
                )

            connection.execute(
                """
                INSERT INTO admin_project_state
                    (source_id, site_project_id, first_observed_at_utc, current_status,
                     current_proposal_count, tracking_state, lane, scheduled_interval_min,
                     last_observed_at_utc)
                VALUES (?, ?, ?, ?, ?, 'Active', ?, 2, ?)
                ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                    current_status = excluded.current_status,
                    current_proposal_count = excluded.current_proposal_count,
                    last_observed_at_utc = excluded.last_observed_at_utc;
                """,
                (SOURCE, site_id, utc(discovered), status, proposals, 1 + (index % 3), utc(enriched)),
            )

            # Multi-snapshot progression (discovery, +4h, +12h, +30h, +80h)
            snapshot_offsets = (
                (discovered, "Open", max(1, proposals // 5)),
                (discovered + timedelta(hours=4), "Open", max(2, (proposals * 2) // 5)),
                (discovered + timedelta(hours=12), "Open", max(3, (proposals * 3) // 5)),
                (discovered + timedelta(hours=30), status, max(4, (proposals * 4) // 5)),
                (discovered + timedelta(hours=80), status, proposals),
            )
            for snapshot_index, (observed, snap_status, snap_proposals) in enumerate(snapshot_offsets):
                connection.execute(
                    """
                    INSERT OR IGNORE INTO project_snapshots
                        (source_id, site_project_id, project_id, observed_at_utc, status,
                         proposal_count, budget_raw, description_hash, content_hash,
                         enrichment_status, auth_mode, fencing_token)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 'Enriched', 'anonymous', 'e2e-fixture');
                    """,
                    (
                        SOURCE,
                        site_id,
                        site_id,
                        utc(observed),
                        snap_status,
                        snap_proposals,
                        f"{budget} ر.س",
                        f"description-{site_id}-{snapshot_index}",
                        f"content-{site_id}-{snapshot_index}",
                    ),
                )

            # Lifecycle transition events (including <24h same-day awards & multi-day awards)
            connection.execute(
                """
                INSERT INTO lifecycle_events
                    (source_id, site_project_id, project_id, event_type, previous_status,
                     new_status, previous_state, new_state, evidence_token, observed_at_utc, error_code)
                VALUES (?, ?, ?, 'enriched', NULL, 'Open', 'Active', 'Active', 'e2e-fixture', ?, NULL);
                """,
                (SOURCE, site_id, site_id, utc(enriched)),
            )
            if status in ("InProgress", "Completed", "Closed"):
                award_delay_hours = 4 + (index % 10) * 6 if status in ("InProgress", "Completed") else 36 + (index % 8) * 12
                event_at = discovered + timedelta(hours=award_delay_hours)
                connection.execute(
                    """
                    INSERT INTO lifecycle_events
                        (source_id, site_project_id, project_id, event_type, previous_status,
                         new_status, previous_state, new_state, evidence_token, observed_at_utc, error_code)
                    VALUES (?, ?, ?, 'rechecked', 'Open', ?, 'Active', ?, 'e2e-fixture', ?, NULL);
                    """,
                    (
                        SOURCE,
                        site_id,
                        site_id,
                        status,
                        "Active" if status == "InProgress" else "Terminal",
                        utc(event_at),
                    ),
                )

            work_status = "pending" if index < 6 else "retryable" if index < 10 else "failed" if index < 12 else "completed"
            connection.execute(
                """
                INSERT INTO admin_work_items
                    (source_id, site_project_id, kind, status, lane, due_at_utc,
                     attempt_count, created_at_utc, completed_at_utc)
                VALUES (?, ?, 'enrichment', ?, ?, ?, ?, ?, ?)
                ON CONFLICT(source_id, site_project_id, kind) DO UPDATE SET
                    status = excluded.status,
                    lane = excluded.lane,
                    due_at_utc = excluded.due_at_utc,
                    completed_at_utc = excluded.completed_at_utc;
                """,
                (
                    SOURCE,
                    site_id,
                    work_status,
                    1 + (index % 3),
                    utc(now - timedelta(minutes=index)),
                    index % 3,
                    utc(discovered),
                    utc(now) if work_status == "completed" else None,
                ),
            )

        # 3. v4 User Profile, Tags, and Profile Snapshots
        connection.execute(
            """
            INSERT INTO user_profile
                (source_id, username, target_band, availability, usual_speed_days, completeness_missing_json, updated_at)
            VALUES (?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(source_id) DO UPDATE SET
                username = excluded.username,
                target_band = excluded.target_band,
                availability = excluded.availability,
                usual_speed_days = excluded.usual_speed_days,
                completeness_missing_json = excluded.completeness_missing_json,
                updated_at = excluded.updated_at;
            """,
            (SOURCE, "mostaql_dev_user", "500-1500", "available", 7, "[]", utc(now)),
        )
        for kind, slug, name in (
            ("skill", "ai-llm-rag", "AI / LLM & RAG"),
            ("skill", "dotnet-blazor", ".NET / Blazor"),
            ("skill", "n8n-automation", "n8n / Automation"),
            ("skill", "ui-ux", "UI / UX"),
            ("interest", "saas-mvp", "SaaS MVP"),
            ("interest", "api-integration", "API Integration"),
        ):
            connection.execute(
                """
                INSERT INTO user_profile_tags (source_id, kind, slug, name)
                VALUES (?, ?, ?, ?)
                ON CONFLICT(source_id, kind, slug) DO UPDATE SET name = excluded.name;
                """,
                (SOURCE, kind, slug, name),
            )
        connection.execute("DELETE FROM profile_snapshots WHERE source_id = ?;", (SOURCE,))
        for offset_h, ok_flag, err_kind, body_bytes, pages in (
            (12, 1, None, 184320, 3),
            (6, 0, "session_expired", 2048, 0),
            (1, 1, None, 196608, 3),
        ):
            connection.execute(
                """
                INSERT INTO profile_snapshots
                    (source_id, crawled_at, ok, fields_json, error_kind, http_status, body_bytes, pages_read)
                VALUES (?, ?, ?, ?, ?, 200, ?, ?);
                """,
                (
                    SOURCE,
                    utc(now - timedelta(hours=offset_h)),
                    ok_flag,
                    json.dumps({"username": "mostaql_dev_user", "skills": 4}) if ok_flag else None,
                    err_kind,
                    body_bytes,
                    pages,
                ),
            )

        # 4. v4 Performers (12 performers spanning 5.0★, 4.5-4.9★, <4.5★, and unrated)
        ratings = (5.0, 5.0, 4.8, 4.7, 4.6, 4.3, 4.1, None, 5.0, 4.8, 4.4, None)
        for i in range(1, 13):
            perf_key = f"performer-{i}"
            connection.execute(
                """
                INSERT INTO performers
                    (source_id, performer_key, display_name, profile_url, avatar_url, rating,
                     completed_projects_count, completion_rate, live_presence, last_seen_at, fields_json)
                VALUES (?, ?, ?, ?, NULL, ?, ?, ?, ?, ?, ?)
                ON CONFLICT(source_id, performer_key) DO UPDATE SET
                    display_name = excluded.display_name,
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    completion_rate = excluded.completion_rate,
                    live_presence = excluded.live_presence,
                    last_seen_at = excluded.last_seen_at;
                """,
                (
                    SOURCE,
                    perf_key,
                    f"Synthetic Performer {i}",
                    f"https://example.invalid/u/{perf_key}",
                    ratings[i - 1],
                    4 + i * 3,
                    round(0.78 + (i % 5) * 0.04, 2),
                    "online" if i % 2 == 0 else "recent",
                    utc(now - timedelta(minutes=i * 15)),
                    json.dumps({"badge": "verified" if i <= 5 else "standard"}),
                ),
            )

        # 5. v4 Project Bidders & Project Bids (64 bids across projects so >= MinimumBidSample=30)
        for p_idx in range(16):
            site_id = FIRST_SITE_ID + p_idx
            discovered = now - timedelta(days=(p_idx * 41) % 42, hours=(p_idx * 5) % 24, minutes=(p_idx * 11) % 60)
            for b_idx in range(4):
                perf_num = ((p_idx * 3 + b_idx) % 12) + 1
                perf_key = f"performer-{perf_num}"
                amount = float(180 + (p_idx % 5) * 90 + b_idx * 45)
                days = 5 + b_idx * 3
                seen_at = discovered + timedelta(minutes=8 + b_idx * 14 + (p_idx % 5) * 3)
                connection.execute(
                    """
                    INSERT INTO project_bidders
                        (source_id, site_project_id, performer_key, display_name, bid_amount, bid_text, delivered_days, state, seen_at)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
                    ON CONFLICT(source_id, site_project_id, performer_key) DO UPDATE SET
                        bid_amount = excluded.bid_amount,
                        delivered_days = excluded.delivered_days,
                        state = excluded.state,
                        seen_at = excluded.seen_at;
                    """,
                    (
                        SOURCE,
                        site_id,
                        perf_key,
                        f"Synthetic Performer {perf_num}",
                        amount,
                        f"Proposal {b_idx + 1} for project {site_id}.",
                        days,
                        "awarded" if (p_idx % 3 == 0 and b_idx == 0) else "submitted",
                        utc(seen_at),
                    ),
                )
                connection.execute(
                    """
                    INSERT OR IGNORE INTO project_bids
                        (source_id, site_project_id, bidder_key, bid_amount_text, bid_days, observed_at, payload_json)
                    VALUES (?, ?, ?, ?, ?, ?, ?);
                    """,
                    (
                        SOURCE,
                        site_id,
                        perf_key,
                        f"{int(amount)}",
                        days,
                        utc(seen_at),
                        json.dumps({"amount": amount, "days": days, "synthetic": True}),
                    ),
                )

        # 6. User Bids
        for i, outcome in enumerate(("won", "pending", "lost", "won", "pending", "withdrawn")):
            site_id = FIRST_SITE_ID + i
            my_bid = 300.0 + i * 100
            connection.execute(
                """
                INSERT INTO user_bids
                    (source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
                     project_title, category, delivered_days, bid_created_at, awarded_at)
                VALUES (?, ?, ?, ?, ?, ?, 'Development', ?, ?, ?)
                ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                    my_bid_amount = excluded.my_bid_amount,
                    agreed_deal_price = excluded.agreed_deal_price,
                    outcome = excluded.outcome;
                """,
                (
                    SOURCE,
                    site_id,
                    my_bid,
                    my_bid if outcome == "won" else None,
                    outcome,
                    f"Fixture project {i + 1:02d}",
                    7 + i,
                    utc(now - timedelta(days=i + 1)),
                    utc(now - timedelta(days=i)) if outcome == "won" else None,
                ),
            )

        # 7. Telemetry Events across recent hours (for Parser DOM Drift & HTTP telemetry)
        for idx in range(24):
            occurred = now - timedelta(hours=23 - idx, minutes=(idx * 7) % 50)
            connection.execute(
                """
                INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json)
                VALUES (?, 'enrichment_http', ?, ?, ?);
                """,
                (
                    SOURCE,
                    utc(occurred),
                    "warn" if idx % 9 == 0 else "info",
                    json.dumps(
                        {
                            "synthetic": True,
                            "status": 429 if idx == 17 else 200,
                            "latency_ms": 180 + (idx % 6) * 45,
                            "title_missing": False,
                            "budget_missing": idx % 10 == 0,
                            "skills_missing": idx % 12 == 0,
                            "proposals_missing": idx % 8 == 0,
                        }
                    ),
                ),
            )

        connection.execute(
            """
            INSERT INTO admin_source_state
                (source_id, next_discovery_at_utc, last_discovery_at_utc,
                 last_success_at_utc, auth_mode, effective_rpm)
            VALUES (?, ?, ?, ?, 'anonymous', 8.0)
            ON CONFLICT(source_id) DO UPDATE SET
                last_discovery_at_utc = excluded.last_discovery_at_utc,
                last_success_at_utc = excluded.last_success_at_utc,
                auth_mode = excluded.auth_mode,
                effective_rpm = excluded.effective_rpm;
            """,
            (SOURCE, utc(now + timedelta(minutes=1)), utc(now), utc(now)),
        )
        connection.commit()
    except Exception:
        connection.rollback()
        raise
    finally:
        connection.close()


if __name__ == "__main__":
    if len(sys.argv) not in (2, 3) or (len(sys.argv) == 3 and sys.argv[2] != "--clear"):
        raise SystemExit("usage: seed_populated_admin.py <admin_live.db> [--clear]")
    seed(Path(sys.argv[1]).resolve(), clear_only=len(sys.argv) == 3)
