# Parity Audit Report — MostaqlK multi-platform baseline

Generated: 2026-12-12T13:07:35+00:00 · schema v1
Source DB: `apps\admin\.data\admin_live.db` · sample guard N>=100

Fidelity classes: `Exact` (coverage >= 95%), `PartialProxy` (5-95% or
lossy/derived), `Unsupported` (<5% or platform does not expose the
signal). `UNSUPPORTED` is recorded as NULL semantics, never zero.

## Capability matrix (Axis 1 — keys & witnesses)

| Capability | mostaql | nafezly | upwork |
|---|---|---|---|
| `marketPulse` | Exact (100%, n=235) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `awardOutcomes` | Unsupported (2%, n=4) | PartialProxy (84%, n=110) | Unsupported (0%, n=0) |
| `bidVelocity` | Exact (100%, n=235) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `economics` | Unsupported (0%, n=1) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `skills` | Unsupported (0%, n=1) | PartialProxy (72%, n=94) | Unsupported (0%, n=0) |
| `clients` | Exact (100%, n=235) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `bidderProfiles` | Unsupported (0%, n=0) | PartialProxy (66%, n=87) | Unsupported (0%, n=0) |
| `timing` | Exact (100%, n=235) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `contentBriefs` | Exact (100%, n=235) | Exact (100%, n=131) | Unsupported (0%, n=0) |
| `attachments` | Unsupported (0%, n=0) | Unsupported (0%, n=0) | Unsupported (0%, n=0) |
| `sniperScoring` | Unsupported (0%, n=1) | PartialProxy (72%, n=94) | Unsupported (0%, n=0) |
| `calibration` | Unsupported (0%, n=0) | Unsupported (0%, n=0) | Unsupported (0%, n=0) |

## Value taxonomies (Axis 2 — raw -> canonical)

### mostaql

- projects: **235** (2026-12-05T13:44:21.8056013+00:00 → 2026-12-12T12:54:51.3726958+00:00) · _120 E2E fixture rows excluded_
- `project_status` raw: `{'None': 234, 'مفتوح': 1}`
  canonical: `{'مفتوح': 'open'}` · **NULL:** 234
- `budget`: shapes={'exact': 1} currencies={'USD': 1} unparseable=0
- `enrichment_status`: {'Pending': 234, 'Enriched': 1} — **234/235 Pending** (detail fields like budget/skills/status are absent until enriched; capability coverage below is measured over ALL projects including pending)

### nafezly

- projects: **131** (2026-12-05T13:44:21.7373655+00:00 → 2026-12-12T12:50:21.8216361+00:00)
- `project_status` raw: `{'مفتوح': 91, 'مكتمل': 24, 'تحت التنفيذ': 10, 'مغلق': 6}`
  canonical: `{'مفتوح': 'open', 'مكتمل': 'completed', 'تحت التنفيذ': 'in_progress', 'مغلق': 'closed'}`
- `budget`: shapes={'range': 131} currencies={'USD': 131} unparseable=0
- `enrichment_status`: {'Enriched': 94, 'Pending': 37} — **37/131 Pending** (detail fields like budget/skills/status are absent until enriched; capability coverage below is measured over ALL projects including pending)

### upwork

- projects: **0** (None → None)
- _no local scrape data — registry entry only_

## Cross-platform comparability caveats

- budget currencies per platform: `{'mostaql': {'USD'}, 'nafezly': {'USD'}}` — shared: `{'USD'}`
- budget shapes per platform: `{'mostaql': {'exact'}, 'nafezly': {'range'}}` — shared: `NONE`
- Economics comparisons across platforms are `PARTIAL_PROXY` until FX normalization and range-vs-exact bridging are applied (Mostaql emits exact SAR, Nafezly emits USD ranges).

## Exclusive capabilities

| Platform | Key | Fidelity | Probe | Witnesses |
|---|---|---|---|---|
| mostaql | `dormantAudit45d` | Unsupported | projects_with_45d_snapshot_span | 0 |
| nafezly | `supervisedEscrow` | Unverified | supervision_keyword_in_title | 0 |
| upwork | `connectsAndSpend` | Unsupported | no_local_data (upwork not scraped) | — |
