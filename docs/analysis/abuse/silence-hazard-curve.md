---
name: Time-Gated Silence Hazard Curve (S_ghost)
page: /admin/abuse
kind: model-curve
data-shape: continuous exponential hazard function over elapsed hours (0h to 96h) across bid tiers
interaction: interactive
variations: none
uses: [_algorithms/time-gated-silence-hazard, _helpers/status-color, _helpers/nice-ticks, _helpers/format-value]
---

# Time-Gated Silence Hazard Curve (`S_ghost`)

## 1. Question & audience

"How does AASE avoid punishing brand-new projects with `0` messages while still
flagging ghost/spam projects that ignore dozens of bids for 24–48 hours?"
Literacy tier: **B** (`C-1`).
**Consolidation check:** explains Component 2 (`28%` weight) of AASE; lives
beside `economic-shock-curve` in Mathematical Mechanics.

## 2. What the viewer sees

|   | meaning                                               | unit / scale                 |
| - | ----------------------------------------------------- | ---------------------------- |
| X | elapsed listing age since `listed_at` (`0h` to `96h`) | hours, linear (`nice-ticks`) |
| Y | silence hazard score `S_ghost`                        | `0–100%`, zero-based         |

### Reading aids (tier B, `C-1`)

| slot         | this chart                                                                                                                                                                            |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| plain title  | "How silence becomes suspicious over time"                                                                                                                                            |
| how to read  | "Brand-new listings (<6h) stay near zero even with 0 messages; suspicion rises only as hours pass with unanswered bids, and drops to 0% immediately once the client messages anyone." |
| takeaway     | "At `4h` (early newcomer), hazard is `<= 15.4%`; by `48h` with `10+` unanswered bids, hazard reaches `86.5%`."                                                                        |
| simpler view | 4-row milestone readout (`2h`, `4h`, `24h`, `48h`)                                                                                                                                    |

## 3. Marks & layers

| # | drawable (role)                                                                                                     | represents                                                | source                                  | drawn when | label                                                         |
| - | ------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------- | --------------------------------------- | ---------- | ------------------------------------------------------------- |
| 1 | **Full silence hazard (`0 comms · 10+ bids`)** (data series, `[EXCEPTION]` smooth dense curve per `M2`, alarm role) | asymptotic `1 - exp(-t/24)`                               | `_algorithms/time-gated-silence-hazard` | always     | legend `"0 Comms · 10+ Bids (Full Hazard)"`                   |
| 2 | **Early low-bid hazard (`0 comms · 3 bids`)** (data series, dashed caution role)                                    | attenuated curve at `b = 3` (`0.545x`)                    | `_algorithms/time-gated-silence-hazard` | always     | legend `"0 Comms · 3 Bids (Early Newcomer)"`                  |
| 3 | **Active comms (`>= 1 comm`)** (reference line, ok role)                                                            | `S_ghost = 0%` immediately upon any client message        | constant `0%`                           | always     | legend `">= 1 Comm (Silence Cleared)"`                        |
| 4 | **Reference milestones** (reference lines + annotations)                                                            | `4h` newcomer protection & `48h` maturity point (`86.5%`) | `MATURITY_RISK_H`                       | always     | header tags `"Newcomer Safe (<6h)"`, `"48h Maturity (86.5%)"` |

## 4. Data it needs

- **Data shape:** closed-form model curve · **Grain:** dense hour grid
  (`0..96h`, step `1h`) · **Default span:** `0..96h` · **Freshness:** static
  algorithm parameters (`tau = 24h`, `b_sat = 10`).
- **Clean entities:** none required (pure function visualization; displays
  capability caveat when Upwork is selected).
- **View-ready structure:**
  `curves: [{ scenario_id, points: [{ hour, s_ghost_pct }] }]`

## 5. Calculation

Delegates to `_algorithms/time-gated-silence-hazard.md` evaluated for
`t = 0..96h` across three illustrative scenarios (`c=0, b>=10`; `c=0, b=3`;
`c>=1`).

## 6. Parameters

Algorithm-owned (`tau_hours = 24.0`, `b_sat = 10`, `floor_bid_weight = 0.35`).

## 7. More than one series or variable

3 fixed pedagogical scenario curves distinguished by status color role AND dash
pattern (`M7`). Not parameterized by platform (shows note when Upwork is active
that `S_ghost` is omitted for Upwork).

## 8. States (concrete)

| state (scope)                                 | treatment | what the viewer sees                                                                                                                                              |
| --------------------------------------------- | --------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (context: Upwork only selected) | `warn`    | inline notice "Upwork masks communication counts — AASE omits `S_ghost` and re-normalizes remaining signals for Upwork" (model curve stays visible for reference) |

## 10. Interaction

| alias | fills                                                             |
| ----- | ----------------------------------------------------------------- |
| `H`   | tooltip fields: elapsed hour `t`, `S_ghost %` for all 3 scenarios |
| `S`   | selectable: scenario curves                                       |
| `F`   | ignores `platforms` except for Upwork capability caveat note      |

- **URL parameters:** `platforms`.

## 11. Worked example

At `t = 2h, b = 3, c = 0` (`M-2026-1207`):
`(1 - e^(-2/24)) * (0.35 + 0.65 * 0.3) = 0.080 * 0.545 = 4.4%`. At
`t = 48h, b = 38, c = 0` (`M-2026-1204`): `(1 - e^(-2)) * 1.0 = 86.5%`. Live
project `1295093` (`c = 20`): `0.0%`.

## 12. Reading guide

- Explains why `abuse-flow-surge` marks the latest 2 days `PROVISIONAL`:
  projects need `~48h` to realize `86.5%` of their silence hazard.
- **Does not prove:** `0` messages after `48h` means a scam on its own
  (`S_ghost` has `28%` weight; it needs converging red flags to cross `>= 65`).

## 13. Open decisions

- None.
