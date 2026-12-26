---
name: Desktop Project Details
url: desktop://project-details?projectId=[id]&sourceId=[source]
access: public
---

# Desktop Project Details

Full enriched project view (`ProjectDetailsPage.xaml` ->
`Layouts/ProjectDetailsWindowsLayout.xaml`) composed dynamically from
`ISourceDescriptor.SchemaMap` via `DetailSchemaRenderer`.

**Status:** `shipped (main)` / `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/project-details.html`](../../../design/surfaces/desktop/pages/project-details.html)

## Inside

- Top bar with `<back button>`, `<project title>`,
  `<source / enrichment / discovery date chips>`, and
  `<external source link button>`
- Decision strip with `<5-fact metric cells>` (`الميزانية`, `مدة التسليم`,
  `العروض المقدمة`, `الحالة`, `نُشر`, LTR-isolated currency, missing facts
  omitted)
- Expandable `<project description>` with `<show-more toggle>` and
  `<skill chips>`
- Capability-gated `<executor info card>` (`HasExecutorInfo`) and
  `<client / project owner card>`
- Footer bar with `<copy link action>`, `<mark-read and back action>`, or
  `<retry enrichment action>` on `Failed`
