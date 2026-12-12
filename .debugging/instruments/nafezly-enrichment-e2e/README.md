# nafezly-enrichment-e2e

Permanent debug instrument (dbug): live end-to-end enrichment probe for the
project-page attachment pipeline.

## What it exercises

The **real production components**, not mocks:

```
NafezlyFetcher / MostaqlFetcher        (live HTTP to the source site)
  -> ISourceEnrichment                 (NafezlyEnrichment / MostaqlEnrichment)
  -> EnrichmentService                 (DownloadAssets = true)
     -> AssetDownloadService           (approved-URI gate + byte download)
  -> ProjectRepository.UpsertDetailsAsync
     -> SQLite (schema migrated to current version on open)
```

It then verifies the persisted `projects` row, the `assets` rows (local_path +
size_bytes populated), and that downloaded files exist on disk under `out/`.

## Usage

```bash
cd .debugging/instruments/nafezly-enrichment-e2e
dotnet run -- [siteProjectId] [source] [--keep-db]
```

| Arg | Default | Notes |
|---|---|---|
| `siteProjectId` | `60254` | numeric project id on the source site |
| `source` | `nafezly` | `nafezly` or `mostaql` |
| `--keep-db` | off | keep the scratch DB between runs (default: fresh DB each run) |

Requires network access to the source site and a current .NET SDK. No
credentials are needed — nafezly project pages (including public CDN
attachment chips) and mostaql listings are anonymous.

## Output

- Console: one `PASS`/`FAIL` line per check; exit code 0 only if all pass.
- `out/` (git-ignored): scratch SQLite DB + downloaded attachment files.

## Known scope limits

- Exercises the **engine** pipeline. The admin Blazor ingestion path
  (`AdminIngestionStore`) persists `assets_text` into `project_snapshots`
  instead of the `assets` table — covered separately by Admin.Tests.
- Attachment *bytes* download is the desktop/worker path
  (`EnrichmentService.DownloadAssets`), which this instrument enables.
