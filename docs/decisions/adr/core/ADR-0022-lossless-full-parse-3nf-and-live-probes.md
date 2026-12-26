# ADR-0022 — Lossless Full-Parse 3NF Persistence & Live-Probe Source Onboarding

| Field          | Value                                                                              |
| -------------- | ---------------------------------------------------------------------------------- |
| Status         | Accepted                                                                           |
| Date           | 2026-12-26                                                                         |
| Deciders       | Owner (delegated full implementation autonomy, `/full-access-mode` session)        |
| Technical area | Database (core schema v14 → v15), sources, tools, feature flags                    |
| Supersedes     | —                                                                                  |
| Superseded by  | —                                                                                  |
| Plan           | `sources-upwork-elharefa-plan.md` (repo root)                                      |

## Question the work asked

Two new sources (Upwork, Elharefa) must join Mostaql/Nafezly under OCP, `/ff`,
`/fc`, the transport ladder, and the Multi-Soul Access Vessel — and every source
must persist **100% of displayed data** in strict 3NF with zero JSON blobs. How
do we capture ground truth before writing parsers, where does the extra data
live, and how do the two sources differ architecturally?

## Context

- Parsers historically dropped displayed fields (badges, client stats, screening
  questions, extra metadata rows). The plan mandates lossless persistence.
- `CoreSchemaModule` was at v14 after ADR-0020's 3NF normalization; canonical
  fields already live in `projects`, `owners`, `project_skills`,
  `project_bidders`, `assets`.
- Selector work was previously guess-driven; Upwork's scaffold explicitly
  documented unverified fidelity.

## Live-probe ground truth (verified 2026-12-26, `tools/live-probes/`)

- **mostaql.com / nafezly.com** — Tier 1 `Requests` works; meta panels, owner
  stat tables, and schema.org JSON-LD all server-rendered.
- **elharefa.com** — **not an HTML site**: Angular SPA returning a ~19 KB shell
  on every route. Public data is a JSON API (`api.elharefa.com`): listing via
  `jobs-sitemap.xml`, detail via `GET /jobs/find-by-permalink/{slug}`.
  `/jobrequests*` and `/clients/{id}` are auth-gated (401). Production
  consequence: Elharefa needs a **JSON-API fetcher**, not an HTML parser.
  *Amended 2026-12-27:* the sitemap turned out unnecessary — paginated
  `GET api.elharefa.com/jobs?Index={i}&Size={n}` returns complete job payloads
  per item, so discovery makes zero per-job calls; `find-by-permalink` remains
  the detail path with `Uri.EscapeDataString` for Arabic permalinks. A
  Playwright browser fallback (`IElharefaBrowserFallback` seam, admin host,
  flag `ops.sources.elharefa_fallback.enabled` default off) retries the same
  API once after a primary-path failure.
- **upwork.com** — Tier 2 `Cffi` required; listing works, detail 403s on a fresh
  client but 200s when the WAF session is reused — exactly what
  `SourceTransportPipeline` + `LoxifiCffiHttpEngine` already provide.

## Decision

1. **`tools/live-probes/`** hosts four independent live probes + a shared
   file-based C# engine (`HtmlAgilityPack` + `Loxifi.CurlImpersonate`, versions
   pinned by repo CPM). Two-stage dynamic discovery (listing → detail), zero
   hardcoded project URLs, outputs to gitignored `scratch/live-probes/<src>/`.
   Placed under `tools/` — outside `apps/` (TopologyBoundaryGate) and outside
   `apps/admin/tests` (LiveLaneGate). Engine supports HTML harvest, sitemap
   listing, and JSON-API detail modes; discovered links are restricted to the
   listing/API host.
2. **Core schema v15** adds three 3NF tables — `source_attribute_definitions`
   (per-source attribute catalog: key, section, label, value kind, unit),
   `project_attributes`, `owner_attributes` (entity value rows with ordinal,
   raw + normalized value, `captured_at_utc`). Definitions are `ON DELETE
   RESTRICT` keys; value rows `ON DELETE CASCADE`. No JSON attribute blobs.
   Types gains `AttributeKey`/`AttributeSectionKind`/`AttributeValueKind`
   brands and `SourceAttributeDefinition`/`ScrapedAttributeValue` shapes.
3. **Upwork** upgrades to `TransportTier.Cffi` through `SourceTransportPipeline`
   with probe-verified selectors; **Elharefa** is a new OCP module declaring
   `TransportTier.Requests` with a JSON-API fetcher honoring the same pipeline
   contract.
4. **Cross-surface** integration is declarative only: `rel.sources.upwork.enabled`
   (existing) + `rel.sources.elharefa.enabled` (new) flags, `/fc` manifests,
   Access Vessel souls (Tier 10 flag → Tier 30 host capability → Tier 40 source
   capability → Tier 50/60 plan/quota), and `EffectiveConfigResolver` bounds.
   Zero provider-name `if` branches in shared code.

## Consequences

- `DbWriteContext` write paths upsert definitions + project/owner attributes in
  the same atomic transaction as canonical rows.
- Mostaql/Nafezly parsers emit discovered extra fields so all four sources
  persist losslessly.
- A generic source-blind attributes section renders `project_attributes`
  grouped by `AttributeSectionKind` on Desktop/Mobile; Platform API v1 exposes
  `attributes`/`ownerAttributes` respecting `fieldMask`.
- Reversal boundary: dropping v15 is a schema rollback + flag-off; the
  attribute tables are additive and canonical reads never depend on them.
