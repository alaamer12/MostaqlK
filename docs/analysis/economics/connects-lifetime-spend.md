---
name: Verified Client Lifetime Spend & Connects Cost ROI (Upwork Exclusive)
page: /admin/economics
kind: aggregate
data-shape: categorical comparison across client spend tiers (two metrics on stacked panels)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/owner, _inputs/platform-registry, _helpers/categorical-color, _helpers/status-color, _helpers/domain-fit, _helpers/format-value]
---

# Verified Client Lifetime Spend & Connects Cost ROI (Upwork Exclusive)

## 1. Question & audience

"On Upwork, is paying more Connects (`12–16 C`) to bid on high-spend clients
worth it in terms of median project budget?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** platform-exclusive chart unlocked **only** when
`upwork` is selected (`exclusiveCapabilities.connectsAndSpend`).

## 2. What the viewer sees

Two stacked panels sharing the `5` client lifetime-spend tiers
(`$0 Spent (New)`, `$1–$1k`, `$1k–$10k`, `$10k–$100k`, `$100k+ Enterprise`) —
respecting `C-3` (no dual y-axes for USD vs Connects).

|                 | meaning                                        | unit / scale                   |
| --------------- | ---------------------------------------------- | ------------------------------ |
| X (shared)      | Upwork client historical spend bracket         | `5` ordered categories         |
| Y, top panel    | median posted budget (`USD`)                   | USD, zero-based (`domain-fit`) |
| Y, bottom panel | average Connects required to submit a proposal | integer Connects, zero-based   |

- Frame (`C-2`): Upwork badge + exclusive-signal pill + headline chip
  (`"$100k+ Clients = <x>x Budget"`) + as-of.

## 3. Marks & layers

| # | drawable (role)                                                                    | represents                                  | source              | drawn when        | label                                                    |
| - | ---------------------------------------------------------------------------------- | ------------------------------------------- | ------------------- | ----------------- | -------------------------------------------------------- |
| 1 | **Median Posted Budget** (data series, columns, top panel)                         | median clean fixed budget per spend bracket | `median_budget_usd` | `upwork` selected | legend "Median Posted Budget ($)" (`categorical` Upwork) |
| 2 | **Avg Connects Cost** (data series, straight-segment line + markers, bottom panel) | mean Connects required per bracket          | `avg_connects`      | `upwork` selected | legend "Avg Connects Required" (`neutral` role)          |

- `[EXCEPTION]` Prototype combined USD bars + Connects line on dual y-axes;
  spec splits into two stacked panels sharing X per `C-3`.

## 4. Data it needs

- **Data shape:** categorical comparison · **Grain:** `lifetime_spend_bucket`
  (Upwork only) · **Default span:** rolling `30 days` · **Freshness:** daily
  rollup.
- **Clean entities:** `_inputs/project` (`budget_point_usd`, `connects_cost`),
  `_inputs/owner` (`lifetime_spend_usd`, `payment_verified`),
  `_inputs/platform-registry`.
- **View-ready structure:**
  `rows: [{ spend_bucket, n_jobs, median_budget_usd, avg_connects,
  usd_per_connect }]`

## 5. Calculation

```text
FOR EACH spend_bucket (Upwork clean projects in last 30d, excluding abusive_high):
    median_budget_usd <- median(budget_point_usd)
    avg_connects      <- mean(connects_cost)
    usd_per_connect   <- median_budget_usd / max(1, avg_connects)
```

## 6. Parameters

| parameter       | value                                       | reason                                     | tunable |
| --------------- | ------------------------------------------- | ------------------------------------------ | ------- |
| `spend_buckets` | `$0 · $1–1k · $1k–10k · $10k–100k · $100k+` | matches Upwork's native client spend tiers | no      |

## 7. More than one series or variable

Single platform (`upwork`); hidden cleanly whenever `upwork` is deselected.

## 8. States (concrete)

| state (scope)                         | treatment  | what the viewer sees                    |
| ------------------------------------- | ---------- | --------------------------------------- |
| `UNSUPPORTED` (Upwork deselected)     | `hide`     | exclusive zone omitted                  |
| `TOO_FEW` (unit: bracket `< 15` jobs) | `annotate` | muted bar + tooltip noting small sample |

## 10. Interaction

| alias | fills                                                                                                                                   |
| ----- | --------------------------------------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: spend tier, median budget (`USD`), avg Connects, derived `$ per Connect`, sample `N` · guide: cross-panel vertical band |
| `F`   | global `platforms` (visible only when `upwork` active)                                                                                  |

- **URL parameters:** `platforms`.

## 11. Worked example

`$0 Spent` jobs: median `$240` at `6 Connects` (`$40/Connect`).
`$100k+ Enterprise` jobs: median `$4,200` at `16 Connects` (`$262.50/Connect` —
`6.6x` better Connects ROI despite costing `2.7x` more Connects).

## 12. Reading guide

- Compare `$ per Connect` in the tooltip rather than raw Connects cost alone.
- **Does not prove:** higher Connects guarantees higher win probability without
  checking competition density.

## 13. Open decisions

- None.
