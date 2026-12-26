---
name: Attachment Conversion Lift
page: /admin/content
kind: aggregate
data-shape: categorical comparison (matured fill rate % by attachment group)
interaction: interactive
variations: none
uses: [_inputs/project, _inputs/project-asset, _inputs/platform-registry, _metrics/matured-fill-rate, _helpers/categorical-color, _helpers/domain-fit, _helpers/format-value]
---

# Attachment Conversion Lift

## 1. Question & audience

"How much more likely is a project to actually hire if the client attached a
PDF spec, Figma file, DOCX brief, or spreadsheet compared to a text-only post?"
Literacy tier: **A** (`C-1`).
**Consolidation check:** isolates file-attachment conversion lift; separate
from description length (`description-length-premium`).

## 2. What the viewer sees

|   | meaning                                                                                                            | unit / scale                   |
| - | ------------------------------------------------------------------------------------------------------------------ | ------------------------------ |
| X | 5 mutually exclusive attachment groups (`PDF / Specs`, `Figma / Design`, `DOCX Brief`, `XLSX / Data`, `Text-Only`) | ordered categorical            |
| Y | 21-day matured fill rate (%)                                                                                       | `%`, zero-based (`domain-fit`) |

## 3. Marks & layers

| # | drawable (role)                                      | represents                                        | source          | drawn when                                                   | label                                   |
| - | ---------------------------------------------------- | ------------------------------------------------- | --------------- | ------------------------------------------------------------ | --------------------------------------- |
| 1 | **Attachment fill-rate bars** (data series, columns) | `matured-fill-rate` per attachment group          | `fill_rate_pct` | platform has `attachments = true` AND `awardOutcomes = true` | legend = platform (`categorical-color`) |
| 2 | **Text-Only baseline** (reference line)              | `Text-Only` fill rate for instant lift comparison | `text_only_pct` | single-platform mode                                         | edge label "Text-Only baseline"         |

## 4. Data it needs

- **Data shape:** categorical rate comparison · **Grain:**
  `(source_id, asset_group)` · **Default span:** `90d` matured cohort
  (`listed_at <= now - 21d`) · **Freshness:** daily rollup.
- **Clean entities:** `_inputs/project`, `_inputs/project-asset`,
  `_inputs/platform-registry` (`attachments`, `awardOutcomes`).
- **View-ready structure:**
  `rows: [{ source_id, asset_group, n_projects, fill_rate_pct,
  lift_pp_vs_text_only }]`

## 5. Calculation

Assigns each matured project on supported platforms to its highest-priority
`asset_group` (`PDF / Specs` > `Figma / Design` > `DOCX Brief` > `XLSX / Data`
> `Text-Only`) and computes `matured-fill-rate` per group.

## 6. Parameters

| parameter     | value                  | reason                                      | tunable |
| ------------- | ---------------------- | ------------------------------------------- | ------- |
| `min_group_n` | `15` (`cohort-sample`) | avoids noisy percentages on rare file types | yes     |

## 7. More than one series or variable

Currently supported by `Mostaql` and `Nafezly` (`attachments = true` on both —
nafezly flipped 2026-12-12 when project-card CDN chips were found public);
scales automatically as future platforms expose attachment metadata.

## 8. States (concrete)

| state (scope)                              | treatment       | what the viewer sees                                                                                                        |
| ------------------------------------------ | --------------- | --------------------------------------------------------------------------------------------------------------------------- |
| `UNSUPPORTED` (all selected, e.g., Upwork) | `replace`       | unsupported card explaining the platform restricts attachments to logged-in sessions + "Include Supported Platforms" button |
| `UNSUPPORTED` (subset)                     | `hide` + `warn` | unsupported platforms omitted with inline warning banner                                                                    |
| `TOO_FEW` (unit: group `< 15` projects)    | `annotate`      | hatched bar + tooltip noting low attachment count                                                                           |

## 10. Interaction

| alias | fills                                                                                                       |
| ----- | ----------------------------------------------------------------------------------------------------------- |
| `H`   | tooltip fields: platform, attachment group, fill rate `%` (`1` decimal), lift `pp` vs Text-Only, sample `N` |
| `F`   | global `platforms`                                                                                          |

- **URL parameters:** `platforms`.

## 11. Worked example

On `Mostaql`: `PDF / Specs` = `58.4%` (`+19.4pp` vs `Text-Only` `39.0%`),
`Figma / Design` = `54.2%`, `DOCX Brief` = `50.8%`, `XLSX / Data` = `48.1%`.
Live project `1295093` had `0` rows in `assets` -> classified `Text-Only`.

## 12. Reading guide

- Clients who take time to attach specs or wireframes demonstrate concrete
  budget commitment.
- **Does not prove:** a text-only project with rich technical detail won't hire
  — check `description-length-premium`.

## 13. Open decisions

- `O-12`: confirm priority tie-break when a project attaches both PDF and Figma
  files (or allow multi-membership with explicit count caveat).
