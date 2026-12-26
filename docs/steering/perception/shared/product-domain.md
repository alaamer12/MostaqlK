# Shared Product Domain

> Core domain concepts, platform boundaries, and data policies invariant across
> Desktop, Mobile, and Admin.
> Technical persistence contract:
> [`../../../architecture/db-architecture.md`](../../../architecture/db-architecture.md).

## Monitored Platforms & Identity

- **Active platforms (`canary`):** **Mostaql** (`mostaql.com`,
  `InternalIdBand = 0`, USD `$` prefix) and **Nafezly** (`nafezly.com`,
  `InternalIdBand = 1_000_000_000_000`, USD `$` suffix).
- **One Identity Per Platform:** Each monitored site is a complete visual and
  data identity (`ISourceDescriptor`), never collapsed into a single merged
  feed (`multi-source-requirements` D1).
- **No Add/Remove Source UI (`D2`):** Sources are developer-defined code
  modules; users toggle enablement in Settings while keeping at least one
  platform enabled.

## Data & Voice Policies

- **Store-and-Forget (Client Archive):** Once a `project_id` is committed,
  client pipelines do not revisit it to poll open->closed transitions (`owners`
  stats are the sole update exception). Admin analytics separately tracks
  market lifecycle status (`lifecycle`, `status-log`).
- **Truthful Voice («حقائق — لا توصيات»):** Never fabricate metadata (such as
  missing country or join dates) or present hand-authored indices as
  statistical probabilities (`R4.1` / `D15`).
- **Capability Honesty:** Missing or gated capabilities never render blank or
  dashed placeholders (`SourceCapabilities`).
