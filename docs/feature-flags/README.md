# Feature flags

The registry of every flag in this project, plus a **Flag Dossier** (a folder
with `index.md`) for the flags that are hard to undo: features closed by
removing code, features on several platforms, or anything with data/migration
impact. Simple flags are just a row here.

- Tier: **`scale`** (`ff.config.json`) — enforced `<type>.<domain>.<sub_feature>[.<scope>]`
  naming, mandatory owner / review-by / cleanup-ticket / parent metadata.
- A flag without an owner and a `Review by` date does not ship.
- Closing a feature by removing code requires a dossier **in the same change**.
- When a flag is retired, its row is removed; its dossier (if any) stays with
  status `retired` as history.
- Keep this table in sync with
  `python ~/.gemini/config/skills/ff/scripts/ff_check.py --dir docs/feature-flags --write-registry`.

## Canonical keys vs legacy aliases

The canonical `scale` keys below are the only keys new code may reference.
During the two-step migration (see
[`../decisions/ff-scale-and-fc-matrix-architecture.md`](../decisions/ff-scale-and-fc-matrix-architecture.md)),
each canonical key dual-reads its legacy `lite` key
(`core.personalization`, `mobile.background_polling`, `platform.api_v1`,
`telegram.*`) when no canonical override is set. Legacy aliases are deleted
one release cycle after every host ships canonical-key builds.

<!-- ff-registry:start -->
| Key | Title | Type | Mode | Status | Parent | Platforms | Owner | Review by | Cleanup ticket | Dossier |
|---|---|---|---|---|---|---|---|---|---|---|
| ops.analytics.bid_history.enabled | Bid history & competitor analysis kill switch | ops | soft-gate | on | — | desktop,mobile,admin | platform | 2027-06-24 | — | [dossier](ops.analytics.bid_history.enabled/index.md) |
| ops.diagnostics.parity_metrics.enabled | Passive parity/drift metrics emission | ops | soft-gate | on | — | all | platform | 2027-06-24 | — | — |
| ops.mobile.background_polling.enabled | Mobile background polling kill switch | ops | soft-gate | on | — | mobile | mobile | 2027-06-24 | — | [dossier](ops.mobile.background_polling.enabled/index.md) |
| ops.personalization.module.enabled | Profile & personalization module kill switch | ops | soft-gate | on | — | desktop,mobile,admin | platform | 2027-06-24 | — | [dossier](ops.personalization.module.enabled/index.md) |
| ops.platform_api.v1.enabled | Platform API v1 group kill switch | ops | soft-gate | on | — | admin,telegram,web | admin | 2027-06-24 | — | [dossier](ops.platform_api.v1.enabled/index.md) |
| ops.sources.elharefa_fallback.enabled | Elharefa Playwright browser fallback | ops | soft-gate | off | rel.sources.elharefa.enabled | admin | admin | 2027-06-01 | — | [dossier](ops.sources.elharefa_fallback.enabled/index.md) |
| ops.sources.module.enabled | Monitored-sources module master kill switch | ops | soft-gate | on | — | desktop,mobile,admin,telegram,web | platform | 2027-06-24 | — | [dossier](ops.sources.module.enabled/index.md) |
| ops.telegram.delivery.enabled | Bot delivery worker kill switch | ops | soft-gate | on | ops.telegram.module.enabled | telegram | telegram | 2027-06-24 | — | — |
| ops.telegram.module.enabled | Telegram bot module master kill switch | ops | soft-gate | on | — | telegram | telegram | 2027-06-24 | — | — |
| ops.telegram.signups.enabled | /start onboarding for unknown chats | ops | soft-gate | on | ops.telegram.module.enabled | telegram | telegram | 2027-06-24 | — | — |
| rel.sources.mostaql.enabled | Mostaql source rollout (fully shipped) | release | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-102 | [dossier](rel.sources.mostaql.enabled/index.md) |
| rel.sources.nafezly.enabled | Nafezly source rollout (fully shipped) | release | soft-gate | on | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-103 | [dossier](rel.sources.nafezly.enabled/index.md) |
| rel.sources.upwork.enabled | Upwork source rollout (Desktop-Canary reference) | release | soft-gate | draft | ops.sources.module.enabled | desktop | platform | 2027-02-24 | SRC-101 | [dossier](rel.sources.upwork.enabled/index.md) |
| rel.sources.elharefa.enabled | Elharefa source rollout | release | soft-gate | draft | ops.sources.module.enabled | desktop,mobile,admin | platform | 2027-02-24 | SRC-102 | [dossier](rel.sources.elharefa.enabled/index.md) |
| rel.telegram.delivery.digest_batching | Digest burst collapsing for alert delivery | release | soft-gate | off | ops.telegram.delivery.enabled | telegram | telegram | 2027-02-24 | TG-201 | — |
| rel.telegram.queries.saved_queries | /filter saved-search feeds & query alerts | release | soft-gate | off | ops.telegram.module.enabled | telegram | telegram | 2027-02-24 | TG-203 | — |
| rel.telegram.transport.webhook_mode | Signed webhook transport mode | release | soft-gate | off | ops.telegram.module.enabled | telegram | telegram | 2027-02-24 | TG-202 | — |
<!-- ff-registry:end -->

## Data Safety Rule

**Data is never what you turn off.** Toggling a flag off disables feature
behavior/surfaces only — never drop database tables, columns, or persisted
user data when a flag is switched off. Schema changes remain separate
expand/contract migrations (see
[`../decisions/ff-scale-and-fc-matrix-architecture.md`](../decisions/ff-scale-and-fc-matrix-architecture.md)).
