# Input: `risk-project` (clean entity derived from `project`, `owner`, `status-log`)

Scored anomaly record produced by the AASE engine
(`_algorithms/aase-abuse-scoring.md`).

**Basis:** `derived / stated` — inputs come from `project` (`observed`) +
`owner` (`observed`) + `description_specificity` and `is_peer_developer_role`
(`planned`); mathematical formulas verified via simulation against live project
`1295093` and v3.5 benchmark archetypes.

## Clean (canonical row)

| field                     | type                                                                                                                                                                   | null when                                            |
| ------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------- |
| `project_key`             | link to `project`                                                                                                                                                      | never                                                |
| `source_id`               | platform registry id                                                                                                                                                   | never                                                |
| `scored_at`               | UTC ISO-8601 timestamp                                                                                                                                                 | never                                                |
| `listing_age_hours`       | `(scored_at - listed_at) / 3600s`                                                                                                                                      | never                                                |
| `implied_daily_rate_usd`  | `budget_point_usd / delivery_days`                                                                                                                                     | budget or duration null                              |
| `s_eco`                   | `0..1` economic shock signal                                                                                                                                           | `implied_daily_rate_usd` null and not recurring trap |
| `s_ghost`                 | `0..1` time-gated silence hazard                                                                                                                                       | `bidVelocity = false` or comms null                  |
| `s_acct`                  | `0..1` account age & peer-role signal                                                                                                                                  | `account_age_days` null                              |
| `s_brief`                 | `0..1` specificity deficit (`1 - description_specificity`)                                                                                                             | `description_text` null                              |
| `description_specificity` | `0..1` deterministic rubric score (named APIs, schemas, legal/IP/audit clauses, concrete deliverables vs generic buzzwords)                                            | `description_text` null                              |
| `aase_score`              | decimal `0.0..100.0`                                                                                                                                                   | never (unless zero signals available)                |
| `signal_confidence_pct`   | `0..100` sum of available signal weights                                                                                                                               | never                                                |
| `verdict`                 | `abusive_high` (`>= 65`) · `suspicious_watch` (`45..64.9`) · `stale_benchmark` (non-abuse) · `clean`                                                                   | never                                                |
| `archetype`               | deterministic rule tag (`Impossible $/Day Bot Spam`, `Peer-Dev Pricing Probe`, `Recurring Contract Trap`, `Lead-Gen / Phishing Magnet`, `Stale / Cost-Shock`, `Clean`) | never                                                |
| `is_shield_protected`     | boolean (`description_specificity >= 0.75`)                                                                                                                            | never                                                |

## Cleaning & maturity rules

| #  | rule                                                                                                                                                                                                                                                                                                                     | surfaced as                                |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------ |
| R1 | **48-hour maturity snapshot:** because `s_ghost` rises with `listing_age_hours`, daily abuse trend counts evaluate each project at its `48 h` snapshot (reaching `~86.5%` of asymptotic silence hazard) or its latest score if younger. Any local day where `> 50%` of listings are `< 48 h` old is marked `PROVISIONAL` | provisional marker on latest 2 days        |
| R2 | **Capability-aware re-normalization:** missing signals (e.g., `s_ghost` on Upwork) are omitted and remaining weights re-normalized; `signal_confidence_pct` records the exact available weight sum (`72%` when `s_ghost` is absent)                                                                                      | confidence badge & partial-coverage notice |
| R3 | **Stale isolation:** `stale_benchmark` listings are **never** counted in abusive/flagged surge totals (prevents false bot-wave alerts on slow legitimate projects)                                                                                                                                                       | separate non-abuse category                |
| R4 | **Human-in-the-loop invariant:** AASE verdicts are advisory triage labels only; no automated deletion, hide, or account ban is executed                                                                                                                                                                                  | audit modal invariant                      |

> **Implementation margin (remove once shipped):** Build the deterministic AASE
> scoring engine in `MostaqlK.Capabilities` (consuming `listed_at_utc`,
> `registered_at_utc`, `description`, `budget_*`, and `client_meta`) and
> persist outputs in `risk_projects` (SQLite/DuckDB) once the prerequisite
> columns land.
