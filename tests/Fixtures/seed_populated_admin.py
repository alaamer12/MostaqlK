#!/usr/bin/env python3
"""Seed the isolated Admin E2E SQLite store with deterministic populated rows.

The script only touches the fixed synthetic Mostaql id range below. It never reads or
modifies a user database: the E2E harness supplies the fresh Admin__DataRoot path.
"""

from __future__ import annotations

import sqlite3
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

SOURCE = "mostaql"
FIRST_SITE_ID = 900_001
PROJECT_COUNT = 24
FIRST_OWNER_ID = 800_001
SKILLS = ("AI / LLM & RAG", ".NET / Blazor", "n8n / Automation", "UI / UX")
BUDGETS = (150, 300, 750, 1_200, 2_500, 80)


def utc(value: datetime) -> str:
    return value.astimezone(timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


def seed(database: Path, clear_only: bool = False) -> None:
    if not database.is_file():
        raise SystemExit(f"Admin E2E database does not exist: {database}")

    now = datetime.now(timezone.utc).replace(microsecond=0)
    connection = sqlite3.connect(database, timeout=30)
    try:
        connection.execute("PRAGMA foreign_keys = ON;")
        connection.execute("PRAGMA busy_timeout = 30000;")
        connection.execute("BEGIN IMMEDIATE;")

        connection.execute(
            "DELETE FROM admin_work_items WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM project_snapshots WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM admin_project_state WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM assets WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM project_skills WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM projects_fts WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM discovery_backlog WHERE source_id = ? AND project_id IN (SELECT project_id FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?);",
            (SOURCE, SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )
        connection.execute(
            "DELETE FROM projects WHERE source_id = ? AND site_project_id BETWEEN ? AND ?;",
            (SOURCE, FIRST_SITE_ID, FIRST_SITE_ID + PROJECT_COUNT - 1),
        )

        if clear_only:
            connection.execute(
                "DELETE FROM owners WHERE source_id = ? AND owner_id BETWEEN ? AND ?;",
                (SOURCE, FIRST_OWNER_ID, FIRST_OWNER_ID + 1),
            )
            connection.execute("DELETE FROM admin_source_state WHERE source_id = ?;", (SOURCE,))
            connection.commit()
            return

        for owner_offset in range(2):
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
                    4.8 - owner_offset * 0.3,
                    40 + owner_offset * 17,
                    78.5 - owner_offset * 9.5,
                    utc(now - timedelta(days=180)),
                    3 + owner_offset,
                    2,
                    5,
                    utc(now),
                ),
            )

        for index in range(PROJECT_COUNT):
            site_id = FIRST_SITE_ID + index
            discovered = now - timedelta(days=index % 14, hours=(index * 7) % 24, minutes=(index * 13) % 60)
            enriched = discovered + timedelta(minutes=5)
            budget = BUDGETS[index % len(BUDGETS)]
            owner_id = FIRST_OWNER_ID + (index % 2)
            word_count = (24, 64, 180, 420)[index % 4]
            description = " ".join(["fixture"] * word_count)
            status = "Open" if index % 5 else "InProgress"
            proposals = (index * 7) % 31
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
                    f"Fixture project {index + 1:00}",
                    f"https://example.invalid/projects/{site_id}",
                    f"Fixture Owner {(index % 2) + 1}",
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
            connection.execute(
                "INSERT INTO projects_fts (project_id, title, description, skills) VALUES (?, ?, ?, ?);",
                (site_id, f"Fixture project {index + 1:00}", description, " ".join(SKILLS)),
            )
            for skill in SKILLS:
                connection.execute(
                    "INSERT INTO project_skills (project_id, name, url) VALUES (?, ?, NULL);",
                    (site_id, skill),
                )
            if index % 3 == 0:
                connection.execute(
                    "INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth) VALUES (?, ?, ?, ?, 'pdf', 0);",
                    (site_id, f"fixture-{site_id}.pdf", f"https://example.invalid/assets/{site_id}.pdf", 50_000 + index),
                )
            if index % 5 == 0:
                connection.execute(
                    "INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth) VALUES (?, ?, ?, ?, 'zip', 0);",
                    (site_id, f"fixture-{site_id}.zip", f"https://example.invalid/assets/{site_id}.zip", 100_000 + index),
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

            second_observed = enriched + timedelta(hours=6)
            for snapshot_index, observed in enumerate((discovered, second_observed)):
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
                        status if snapshot_index == 0 else "Open",
                        proposals + snapshot_index * 3,
                        f"{budget} ر.س",
                        f"description-{site_id}-{snapshot_index}",
                        f"content-{site_id}-{snapshot_index}",
                    ),
                )

            work_status = "pending" if index < 4 else "retryable" if index < 6 else "failed" if index == 6 else "completed"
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

        connection.execute(
            """
            INSERT INTO admin_source_state
                (source_id, next_discovery_at_utc, last_discovery_at_utc,
                 last_success_at_utc, auth_mode, effective_rpm)
            VALUES (?, ?, ?, ?, 'anonymous', 2.0)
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
