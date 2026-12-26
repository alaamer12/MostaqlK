# Metric: matured fill rate (21d / 45d audited)

Share of projects in a matured cohort that reached an awarded or completed
state.

- **Used by:** `overview/market-pulse` (KPI), `lifecycle/status-funnel`,
  `lifecycle/latent-hire-audit`, `skills/skill-momentum`,
  `clients/hiring-cohorts`, `clients/supervised-escrow-lift`,
  `content/attachment-lift`, `content/keyword-signals`,
  `scoring/fill-calibration`.
- **Requires:** `awardOutcomes = true`; `UNSUPPORTED` (`NULL`) on platforms
  such as Upwork.
- **Input:** `_inputs/project`, `_inputs/status-log`.
- **Definition:**
  - Standard matured fill rate (`21d`): among projects with
    `listed_at <= now - 21d`,
    `100 * count(status IN {awarded, in_progress, completed}) / count(cohort)`.
  - Mostaql extended audited fill rate (`45d`, exclusive capability
    `dormantAudit45d`): same numerator evaluated at `listed_at <= now - 45d`,
    capturing post-close latent hires (`21d..45d`).
- **Maturity:** cohorts younger than `21d` are excluded from the matured
  denominator so right-censoring never depresses the rate.
- **Minimum sample:** below `skill-sample` (`10`), `cohort-sample` (`15`), or
  `calibration-bin` (`30`) depending on context, mark `TOO_FEW` or apply
  Empirical Bayes shrinkage (`_algorithms/skill-opportunity-and-fair-rate.md`).
