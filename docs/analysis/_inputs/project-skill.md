# Input: `project-skill` (clean entity)

Many-to-many join linking each project to its canonicalized skill tags.

**Basis:** `observed` for Mostaql (`project_skills` table verified with `11`
rows on live project `1295093`, e.g., `ووردبريس -> .../skill/wordpress`,
`الذكاء الاصطناعي -> .../skill/artificial-intelligence`); `stated` for Nafezly
and Upwork.

## Raw

Each platform emits localized skill labels and optional skill slug URLs (Arabic
or English). A single project carries `1..15` skill tags.

## Clean (canonical row)

| field                | type                                                                                       | null when                                |
| -------------------- | ------------------------------------------------------------------------------------------ | ---------------------------------------- |
| `project_key`        | link to `project`                                                                          | never                                    |
| `source_id`          | platform registry id                                                                       | never                                    |
| `raw_skill_name`     | UTF-8 text as scraped                                                                      | never                                    |
| `canonical_skill_id` | normalized cross-platform taxonomy slug (e.g., `wordpress`, `ai-llm-rag`, `dotnet-blazor`) | unmapped (falls back to normalized slug) |
| `skill_category`     | broad grouping (`AI & Data`, `Engineering`, `Mobile`, `CMS / Web`, `E-Commerce`, `Design`) | unmapped (`Other`)                       |
| `skill_url`          | absolute URL on source platform                                                            | platform has no tag URLs                 |

## Cleaning rules

| #  | rule                                                                                                                                                                                                                                                                     | surfaced as          |
| -- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------- |
| K1 | **URL-slug canonicalization:** prefer the English URL slug (`/skill/wordpress` -> `wordpress`) plus synonym alias table (`ووردبريس`, `WordPress`, `إنشاء موقع ووردبريس` -> `wordpress` family) so Arabic and English platforms compare cleanly                           | unmapped-skill share |
| K2 | **Per-project deduplication:** if multiple raw tags on one project collapse to the same `canonical_skill_id` (observed on `1295093`: `ووردبريس` + `إنشاء مدونة ووردبريس` + `إنشاء موقع ووردبريس`), count the project **once** per canonical skill to avoid inflating `N` | collapsed-tag count  |
| K3 | **Keyword fallback:** when a source omits explicit tags, extract from `title` only if marked `extracted_fallback = true` and excluded from strict tag-only bundles unless opted in                                                                                       | fallback-tag share   |

> **Implementation margin (remove once shipped):** Mostaql leaves skill tags
> unstandardized (`ووردبريس`, `إنشاء مدونة ووردبريس`, `إنشاء موقع ووردبريس`).
> Build a pure **Canonical Skill Taxonomy** in `MostaqlK.Capabilities` (mapping
> Arabic/English synonyms and slugs to `canonical_skill_id` + `skill_category`,
> with keyword-rule fallback for unseen tags) and persist both columns in
> `project_skills` / `projection_project_skills`.
