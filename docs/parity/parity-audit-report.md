# Parity Audit Report — MostaqlK multi-platform baseline

Generated: 2026-12-11T18:22:09+00:00 · schema v1
Source DB: `apps\admin\.data\admin_live.db` · sample guard N>=100

Fidelity classes: `Exact` (coverage >= 95%), `PartialProxy` (5-95% or
lossy/derived), `Unsupported` (<5% or platform does not expose the
signal). `UNSUPPORTED` is recorded as NULL semantics, never zero.

## Capability matrix (Axis 1 — keys & witnesses)

| Capability | mostaql | nafezly | upwork |
|---|---|---|---|
| `marketPulse` | Exact (100%, n=209) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `awardOutcomes` | Unsupported (0%, n=0) | PartialProxy (95%, n=107) | Unsupported (0%, n=0) |
| `bidVelocity` | Exact (100%, n=209) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `economics` | Unsupported (0%, n=0) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `skills` | Unsupported (0%, n=0) | PartialProxy (81%, n=91) | Unsupported (0%, n=0) |
| `clients` | Exact (100%, n=209) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `bidderProfiles` | Unsupported (0%, n=0) | PartialProxy (74%, n=84) | Unsupported (0%, n=0) |
| `timing` | Exact (100%, n=209) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `contentBriefs` | Exact (100%, n=209) | Exact (100%, n=113) | Unsupported (0%, n=0) |
| `attachments` | Unsupported (0%, n=0) | Unsupported (0%, n=0) | Unsupported (0%, n=0) |
| `sniperScoring` | Unsupported (0%, n=0) | PartialProxy (81%, n=91) | Unsupported (0%, n=0) |
| `calibration` | Unsupported (0%, n=0) | Unsupported (0%, n=0) | Unsupported (0%, n=0) |

## Value taxonomies (Axis 2 — raw -> canonical)

### mostaql

- projects: **209** (2026-12-05T13:44:21.8056013+00:00 → 2026-12-11T18:06:17.2945673+00:00) · _120 E2E fixture rows excluded_
- `project_status` raw: `{'None': 209}`
  canonical: `{}` · **NULL:** 209
- `budget`: shapes={} currencies={} unparseable=0
- `enrichment_status`: {'Pending': 209} — **209/209 Pending** (detail fields like budget/skills/status are absent until enriched; capability coverage below is measured over ALL projects including pending)

### nafezly

- projects: **113** (2026-12-05T13:44:21.7373655+00:00 → 2026-12-11T17:59:37.8090500+00:00)
- `project_status` raw: `{'مفتوح': 78, 'مكتمل': 20, 'تحت التنفيذ': 9, 'مغلق': 6}`
  canonical: `{'مفتوح': 'open', 'مكتمل': 'completed', 'تحت التنفيذ': 'in_progress', 'مغلق': 'closed'}`
- `budget`: shapes={'range': 113} currencies={'USD': 113} unparseable=0
- `enrichment_status`: {'Enriched': 91, 'Pending': 22} — **22/113 Pending** (detail fields like budget/skills/status are absent until enriched; capability coverage below is measured over ALL projects including pending)

### upwork

- projects: **0** (None → None)
- _no local scrape data — registry entry only_

## Cross-platform comparability caveats

- budget currencies per platform: `{'mostaql': set(), 'nafezly': {'USD'}}` — shared: `NONE`
- budget shapes per platform: `{'mostaql': set(), 'nafezly': {'range'}}` — shared: `NONE`
- Economics comparisons across platforms are `PARTIAL_PROXY` until FX normalization and range-vs-exact bridging are applied (Mostaql emits exact SAR, Nafezly emits USD ranges).

## Exclusive capabilities

| Platform | Key | Fidelity | Probe | Witnesses |
|---|---|---|---|---|
| mostaql | `dormantAudit45d` | Unsupported | projects_with_45d_snapshot_span | 0 |
| nafezly | `supervisedEscrow` | Unverified | supervision_keyword_in_title | 0 |
| upwork | `connectsAndSpend` | Unsupported | no_local_data (upwork not scraped) | — |
