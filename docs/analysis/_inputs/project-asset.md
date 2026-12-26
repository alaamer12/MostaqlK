# Input: `project-asset` (clean entity)

Attachment metadata linked to a project brief.

**Basis:** `observed` for Mostaql (SQLite `assets` table verified on live
project `1295093`: `0` rows when no attachments exist); `stated` for Nafezly
and Upwork (both currently `attachments = false` on unauthenticated public
feeds).

## Raw

Mostaql exposes file names, extensions, and download URLs on the detail page.
Nafezly and Upwork hide attachments behind authenticated bidding sessions.

## Clean (canonical row)

| field             | type                                                                                | null when   |
| ----------------- | ----------------------------------------------------------------------------------- | ----------- |
| `asset_id`        | unique id                                                                           | never       |
| `project_key`     | link to `project`                                                                   | never       |
| `source_id`       | platform registry id                                                                | never       |
| `file_ext`        | lowercase extension (`pdf`, `docx`, `xlsx`, `fig`, `png`, `zip`, `other`)           | unknown     |
| `asset_group`     | `PDF / Specs` · `Figma / Design` · `DOCX Brief` · `XLSX / Data` · `Archive / Other` | never       |
| `file_size_bytes` | integer                                                                             | not exposed |

## Cleaning rules

| #  | rule                                                                                                                                                                                                                                                                          | surfaced as             |
| -- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------- |
| T1 | **Capability gate:** on platforms where `attachments = false`, `0` rows in `assets` means `NULL` (unobservable), **never** `Text-Only`. Exclude those platforms from attachment lift charts (`UNSUPPORTED`)                                                                   | capability banner       |
| T2 | **Extension bucketing:** map `.pdf` -> `PDF / Specs`, `.fig`/`.xd`/`.sketch`/`.psd` -> `Figma / Design`, `.doc`/`.docx` -> `DOCX Brief`, `.xls`/`.xlsx`/`.csv` -> `XLSX / Data`, others -> `Archive / Other`; also detect Figma URLs inside `description_text` when available | uncategorized-ext count |
