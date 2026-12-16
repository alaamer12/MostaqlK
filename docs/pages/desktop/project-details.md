# Desktop: Project Details (`project-details`)

> Full enriched project view composed dynamically from `ISourceDescriptor.SchemaMap` via `DetailSchemaRenderer`.
> Mockup: [`../../../design/surfaces/desktop/pages/project-details.html`](../../../design/surfaces/desktop/pages/project-details.html).

- **Host & Layout:** `apps/maui/Features/Projects/Views/ProjectDetailsPage.xaml` -> `Layouts/ProjectDetailsWindowsLayout.xaml`
- **Route:** `AppRoutes.ProjectDetails(SourceId, long)` (`?projectId=<id>&sourceId=<source>`).
- **Channel Status:** `shipped (main)` (v3 layout) / `canary` (D41 rail alignment + `CurrencyPlacement` prefix/suffix fix + `DetailSchemaRenderer` self-describing `FieldSpec`).
- **Behavior:**
  - Title = scraped project title (`D10`), header chip row (`source`, `enrichment_status`, discovery date), back button, and `SourceLinkButton`.
  - 5-fact decision strip (`الميزانية`, `مدة التسليم`, `العروض المقدمة`, `الحالة`, `نُشر`) with `$` LTR isolation (`FlowDirection="LeftToRight"`) and data-driven omission of missing facts (no empty dashes).
  - Description (clamped with "عرض المزيد" toggle), skill chips, capability-gated `معلومات المنفذ` (`HasExecutorInfo` + `ExecutorName != null`), `صاحب المشروع` card, and footer actions (copy link, mark read + back, or retry enrichment on `Failed`).
