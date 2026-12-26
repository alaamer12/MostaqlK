# Dynamic helpers (contracts)

Every visual or numeric value that depends on active platform count `N`, data
range, theme, locale, or container width is produced by a helper contract below
— never written as a literal in a chart spec (`C-15`).

| helper              | status in MostaqlK                                                                                                               |
| ------------------- | -------------------------------------------------------------------------------------------------------------------------------- |
| `categorical-color` | partially built (platform registry holds identity tokens; needs deterministic N>8 hue derivation for arbitrary skills/platforms) |
| `status-color`      | found (design system tokens for `ok`, `caution`, `alarm`, `neutral`, `accent`)                                                   |
| `sequential-ramp`   | to build (monotonic zero-glare ramp with `P95` cap indicator)                                                                    |
| `nice-ticks`        | to build (linear, log-decade, and calendar/milestone tick generator)                                                             |
| `label-fit`         | partially built (CSS truncation + non-clipping floating tooltip with `dir="auto"` Arabic support; needs axis thinning)           |
| `domain-fit`        | to build (`zero-based`, `padded`, `capped-at-percentile` axis domain solver)                                                     |
| `layout-panels`     | found (container-query responsive grid `1..3` columns adapting to panel count and zone width)                                    |
| `format-value`      | to build (centralized late-rounding formatter enforcing `C-6` across English/Arabic locales)                                     |

## `categorical-color`

- **Inputs:** `entity_id` (platform id, segment id, or archetype id), `theme`,
  optional `active_ids`.
- **Output:** theme-resolved color token + paired secondary cue
  (`marker_shape`, `dash_pattern`).
- **Invariants:** deterministic per `entity_id` across every chart and filter
  combination · independent of platform count or array order · resolves
  registered platform tokens first, then derives perceptually separated hues
  passing contrast requirements when `N` exceeds registered tokens · never
  indexed by array position.

## `status-color`

- **Inputs:** `role` (`ok`, `caution`, `alarm`, `neutral`, `accent`), `theme`.
- **Output:** foreground ink, soft background tint, and border token for the
  active theme.
- **Invariants:** identical semantic meaning across all 13 pages; passes
  contrast in light and future dark themes.

## `sequential-ramp`

- **Inputs:** `value`, `domain` (`min`, `max`, optional `cap_p95`), `base_role`
  (optional platform hue or neutral ramp), `theme`.
- **Output:** ramp color + legend metadata.
- **Invariants:** perceptually uniform and monotonic (lighter = lower, darker =
  higher) · `ZERO` is visually distinct from `NULL` / `TOO_FEW` (hatched) ·
  when capped at `P95`, top legend tick displays `>= <cap>` alongside the true
  maximum.

## `nice-ticks`

- **Inputs:** `domain`, `scale` (`linear`, `log`, `time`, `milestone`),
  `available_px`, `locale`.
- **Output:** ordered `(value, label)` tick pairs.
- **Invariants:** derived strictly from data domain (except explicit milestone
  scales marked `[EXCEPTION]`) · clean steps (`1, 2, 5 x 10^k` for linear/log;
  calendar boundaries for time) · thins gracefully on narrow containers without
  overlapping labels.

## `label-fit`

- **Inputs:** `labels`, `available_px`, `direction` (`ltr`, `rtl`, `auto`),
  `locale`.
- **Output:** display text (truncated preserving discriminating prefix/suffix),
  bidi isolation attribute, and full tooltip payload.
- **Invariants:** handles Arabic RTL project titles and client names inside LTR
  admin tables/axes without character reordering artifacts · zero label overlap
  · full text always reachable via hover/focus tooltip and CSV export.

## `domain-fit`

- **Inputs:** `values` (excluding `NULL`), `policy` (`zero-based`, `padded`,
  `capped-at-percentile`, `unit-interval`).
- **Output:** `[min, max]` axis bounds + optional `true_max` metadata.
- **Invariants:** `zero-based` mandatory for bars and counts · `padded` adds
  breathing room without clipping any real point (never hardcoded to e.g.
  `10–30%`) · `unit-interval` fixes `[0, 100]` for probabilities/percentages.

## `layout-panels`

- **Inputs:** `panel_count`, `container_width_px`, `min_panel_width_px`.
- **Output:** `(columns, rows)` layout configuration.
- **Invariants:** works for `1` to any `N` · never leaves cramped panels below
  `min_panel_width_px` (e.g., 3 side-by-side charts require `>= 1100px`,
  otherwise reflow to 2 or 1) · preserves deterministic registry order.

## `format-value`

- **Inputs:** `value`, `kind` (`count`, `percent`, `currency_usd`,
  `daily_rate`, `duration`, `timestamp`, `z_score`), `context` (`axis` |
  `tooltip` | `table`), `locale`, `zone`.
- **Output:** formatted display string.
- **Invariants:** rounds late per `C-6` · applies tabular numeral alignment ·
  formats `NULL` as explicit `N/A` or `Masked` (never `0`).
