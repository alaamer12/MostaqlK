# Analysis map: MostaqlK Multi-Platform Admin

Global decisions: [`_conventions.md`](_conventions.md) · interactions: [`_interactions.md`](_interactions.md) · data states: [`_states.md`](_states.md) · helpers: [`_helpers.md`](_helpers.md) · discovery findings: [`_context.md`](_context.md).
Documented: **33** charts across **13** pages (derived directly from each chart's front matter; never edited by hand).

## How to read this tree

One file per chart under its page folder (`<page>/index.md` owns page-level filters). Anything shared is defined once in an underscore-named owner file (`_inputs/`, `_metrics/`, `_algorithms/`, `_states.md`, `_interactions.md`, `_conventions.md`, `_helpers.md`) and filled concretely by each chart. Raw forms and cleaning rules live strictly in `_inputs/`. Full 7-phase algorithm design & numerical verification ledger: [`_algorithms/_verification-report.md`](_algorithms/_verification-report.md).

## Documented charts (derived)

| chart | page | kind | data shape | interaction | variations | file |
|---|---|---|---|---|---|---|
| 14-Day Market Pulse | overview | aggregate | daily time series, one point per local day per platform | interactive | none | [market-pulse](overview/market-pulse.md) |
| Day-21 Auto-Close & Day-45 Post-Close Latent Hire Recovery (Mostaql Exclusive) | lifecycle | aggregate | monthly 100% stacked cohort outcomes | interactive | none | [latent-hire-audit](lifecycle/latent-hire-audit.md) |
| Proposal Velocity & Golden Window | lifecycle | derived | elapsed-time quantiles of cumulative proposal inflow | interactive | none | [proposal-velocity](lifecycle/proposal-velocity.md) |
| Project Status Funnel & Time-to-Hire Quantiles | lifecycle | aggregate | categorical comparison (lifecycle stage shares) + companion quantile table | interactive | none | [status-funnel](lifecycle/status-funnel.md) |
| How long projects stay open (Kaplan-Meier survival) | lifecycle | derived | durations with right-censoring summarized at fixed elapsed milestones | interactive | none | [survival-curve](lifecycle/survival-curve.md) |
| Longitudinal Budget Tier Migration (100% Stacked) | economics | aggregate | monthly composition shares (100% stacked) per platform | interactive | none | [budget-tier-migration](economics/budget-tier-migration.md) |
| Verified Client Lifetime Spend & Connects Cost ROI (Upwork Exclusive) | economics | aggregate | categorical comparison across client spend tiers (two metrics on stacked panels) | interactive | none | [connects-lifetime-spend](economics/connects-lifetime-spend.md) |
| Cross-Platform Fair Price & Daily Rate Estimator | economics | derived | interactive parameterized estimate cards per platform | interactive | none | [fair-rate-estimator](economics/fair-rate-estimator.md) |
| 6-Month Posted Estimated GMV Comparison | economics | aggregate | monthly time series per platform (USD) | interactive | none | [posted-gmv](economics/posted-gmv.md) |
| Bundle Price Lift (Dumbbell Bridge) | skills | aggregate | paired categorical comparison (standalone vs bundled median budget) | interactive | none | [bundle-price-lift](skills/bundle-price-lift.md) |
| Opportunity Bubble Matrix (Skills) | skills | derived | 3-variable scatter/bubble (competition x budget x volume) per skill per platform | interactive | none | [opportunity-matrix](skills/opportunity-matrix.md) |
| Skill Momentum & Demand | skills | aggregate | ranked tabular comparison per (platform, skill) | interactive | none | [skill-momentum](skills/skill-momentum.md) |
| Hiring Rate & Account Age Cohorts | clients | aggregate | tabular cohort comparison per platform | interactive | none | [hiring-cohorts](clients/hiring-cohorts.md) |
| Client Segment Composition by Platform | clients | aggregate | categorical percentage comparison across 4 buyer archetypes per platform | interactive | none | [segment-composition](clients/segment-composition.md) |
| Supervised Escrow ("مشرف عليه") & Match-Score Impact (Nafezly Exclusive) | clients | aggregate | paired categorical comparison (Supervised vs Standard briefs) across 4 KPIs | interactive | none | [supervised-escrow-lift](clients/supervised-escrow-lift.md) |
| Bidder Quality Mix by Budget Tier (100% Stacked) | freelancers | aggregate | categorical composition (100% stacked) per budget tier per platform | interactive | none | [bidder-quality-mix](freelancers/bidder-quality-mix.md) |
| 5.0-Star Specialist Response Speed Comparison | freelancers | aggregate | ordered categorical line (median minutes to first 5.0-star bid by budget tier) | interactive | none | [specialist-response-speed](freelancers/specialist-response-speed.md) |
| When projects are posted (24x7 Activity Heatmap) | timing | aggregate | cyclic calendar (weekday x 2-hour slot) averaged over rolling 28 days | interactive | [weekly grid, 24-hour curve] | [activity-heatmap](timing/activity-heatmap.md) |
| Payday Cycle Effect (Days 1–5 vs Month-End) | timing | aggregate | categorical comparison across 3 day-of-month billing periods per platform | interactive | none | [payday-cycle](timing/payday-cycle.md) |
| Attachment Conversion Lift | content | aggregate | categorical comparison (matured fill rate % by attachment group) | interactive | none | [attachment-lift](content/attachment-lift.md) |
| Description Length & Bilingual Technical Premium | content | aggregate | ordered categorical comparison (median budget USD by word-count bucket) | interactive | none | [description-length-premium](content/description-length-premium.md) |
| Intent & Red-Flag Keyword Mining | content | aggregate | filterable tabular phrase signals per platform | interactive | none | [keyword-signals](content/keyword-signals.md) |
| Empirical Fill Probability Calibration | scoring | derived | reliability diagram (predicted fill probability vs realized 21-day fill rate) | interactive | none | [fill-calibration](scoring/fill-calibration.md) |
| Seriousness Score Distribution (0–100) | scoring | aggregate | histogram of active open projects across 6 score buckets per platform | interactive | none | [seriousness-distribution](scoring/seriousness-distribution.md) |
| Live Cross-Platform Opportunity Sniper Queue | scoring | derived | ranked live project table with in-place component breakdown modal | interactive | none | [sniper-queue](scoring/sniper-queue.md) |
| 30-Day Flagged Archetypes Breakdown & AASE Audit Queue | abuse | derived | horizontal categorical count bars + filterable audited project queue with in-place trace modal | interactive | none | [abuse-archetypes](abuse/abuse-archetypes.md) |
| Abuse Flow & Bot-Wave Surge Curve | abuse | derived | daily time series (flagged count or share %) with Poisson-aware Guarded EWMA baseline and control limit | interactive | none | [abuse-flow-surge](abuse/abuse-flow-surge.md) |
| 24-Hour Intraday Abuse Arrival Profile | abuse | aggregate | cyclic 24-hour average arrival profile per platform | interactive | none | [abuse-intraday-profile](abuse/abuse-intraday-profile.md) |
| Log-Space Economic Rate Shock Curve (S_eco) | abuse | model-curve | continuous logistic function evaluated over a log grid of USD/day rates per platform | interactive | none | [economic-shock-curve](abuse/economic-shock-curve.md) |
| Time-Gated Silence Hazard Curve (S_ghost) | abuse | model-curve | continuous exponential hazard function over elapsed hours (0h to 96h) across bid tiers | interactive | none | [silence-hazard-curve](abuse/silence-hazard-curve.md) |
| Data Asymmetry & Completeness Breakdown | parity | raw | horizontal stacked capability counts (HAVE / HAVE MORE / HAVE NOT) per platform | interactive | none | [data-asymmetry](parity/data-asymmetry.md) |
| 14-Day Parser DOM Drift Rate (%) | telemetry | aggregate | daily time series (% fallback/drift rate) per platform | interactive | none | [parser-dom-drift](telemetry/parser-dom-drift.md) |
| Shared Storage Growth (SQLite + DuckDB + Parquet) | settings | raw | monthly stacked area time series (MB) across 3 storage tiers against disk quota | interactive | none | [storage-growth](settings/storage-growth.md) |

## Shared files

| kind | files |
|---|---|
| inputs (`_inputs/`) | [owner](_inputs/owner.md) · [pipeline-telemetry](_inputs/pipeline-telemetry.md) · [platform-registry](_inputs/platform-registry.md) · [project](_inputs/project.md) · [project-asset](_inputs/project-asset.md) · [project-skill](_inputs/project-skill.md) · [proposal-bidder](_inputs/proposal-bidder.md) · [risk-project](_inputs/risk-project.md) · [status-log](_inputs/status-log.md) |
| metrics (`_metrics/`) | [bidder-competition-quality-index](_metrics/bidder-competition-quality-index.md) · [daily-listed-volume](_metrics/daily-listed-volume.md) · [estimated-gmv](_metrics/estimated-gmv.md) · [implied-daily-rate](_metrics/implied-daily-rate.md) · [matured-fill-rate](_metrics/matured-fill-rate.md) · [normalized-competition](_metrics/normalized-competition.md) · [parser-drift-rate](_metrics/parser-drift-rate.md) · [same-day-award-rate](_metrics/same-day-award-rate.md) |
| algorithms (`_algorithms/`) | [_verification-report](_algorithms/_verification-report.md) · [aase-abuse-scoring](_algorithms/aase-abuse-scoring.md) · [guarded-ewma](_algorithms/guarded-ewma.md) · [kaplan-meier](_algorithms/kaplan-meier.md) · [multi-platform-aggregation](_algorithms/multi-platform-aggregation.md) · [opportunity-sniper-scoring](_algorithms/opportunity-sniper-scoring.md) · [robust-log-shock](_algorithms/robust-log-shock.md) · [skill-opportunity-and-fair-rate](_algorithms/skill-opportunity-and-fair-rate.md) · [time-gated-silence-hazard](_algorithms/time-gated-silence-hazard.md) |

## Page filter owners

[overview](overview/index.md) · [lifecycle](lifecycle/index.md) · [economics](economics/index.md) · [skills](skills/index.md) · [clients](clients/index.md) · [freelancers](freelancers/index.md) · [timing](timing/index.md) · [content](content/index.md) · [scoring](scoring/index.md) · [abuse](abuse/index.md) · [parity](parity/index.md) · [telemetry](telemetry/index.md) · [settings](settings/index.md)

## Open decisions (project level)

| id | topic | default adopted | needed to close |
|---|---|---|---|
| `O-2` | Same-day award definition (`overview/market-pulse`) | Rolling `24h` from `listed_at` | Confirm rolling 24h vs same local calendar day |
| `O-4` | Remaining schema & extractor gaps (`listed_at_utc`, `registered_at_utc`, `proposal_lo`/`proposal_hi`, `client_role_text`, `parser_drift_events` DB sink for `FieldDriftLogger`, `canonical_skill_id` taxonomy, `risk_projects`) | `projects.description`, normalized `budget_*`, `project_snapshots`/`lifecycle_events`, `projection_storage_history`, `project_bidders` (Nafezly), and `client_meta` extraction (both sources, 1.0.6) are already implemented; remaining items documented as `planned` | Add SQLite/DuckDB columns, `client_role_text` column+selector, and `Capabilities` taxonomy/AASE |
| `O-6` | Scope of "flagged" in `abuse/abuse-flow-surge` | `abusive_high` (`>= 65`) only | Confirm whether `suspicious_watch` (`45–64.9`) should become an optional secondary toggle |
| `O-8` | Upwork `bids/$100` in `skills/opportunity-matrix` | `ESTIMATED` range midpoint if opted in, else `UNSUPPORTED` | Choose strict omission vs flagged midpoint estimate |
| `O-9` | Upwork hourly jobs in `economics/posted-gmv` | Excluded when weekly hours/duration absent (count surfaced) | Confirm exclusion vs configurable fixed-equivalent heuristic |
| `O-10` | Client `Window Shopper` posting threshold (`clients/segment-composition`) | `hiring_rate < 25%` AND `total_posted >= 3` | Validate threshold against 90d live owner history |
| `O-11` | Dark theme support (`_context.md`, `_conventions.md`) | Role tokens defined; light theme currently implemented | Add dark-theme token mapping when dark mode is enabled |
| `O-12` | Multi-attachment priority tie-break (`content/attachment-lift`) | Priority order `PDF > Figma > DOCX > XLSX > Text-Only` | Confirm priority bucketing vs multi-membership counting |
