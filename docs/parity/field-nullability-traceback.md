# Field Nullability Traceback — why `budget`/`delivery_days`/`project_status` can be NULL

Date: 2026-12-12 · Branch: `feat/gate0-parity-audit-and-ocp-core` · Trigger: live DB showed
`budget`, `delivery_days`, `project_status` at 0% fill for all 209 real Mostaql projects.

This document traces every layer that lets a business-essential field be NULL, reconstructs
the incident that produced the observed NULLs, and classifies every `projects` column by
whether NULL is ever legitimate.

---

## 1. The three-layer answer (why NULL is *possible* at all)

NULLs for detail fields are not a bug in any single component — they are the emergent result
of three deliberate design decisions stacking:

1. **Two-phase ingestion.** Discovery (listing page) and enrichment (detail page) are
   separate pipeline stages. The listing page does not carry budget/status/delivery-days, so
   the row is inserted first and detail fields are filled later.
2. **Nullable schema by design.** The `projects` table was created with every detail column
   nullable so phase-1 inserts can precede phase-2 data.
3. **No post-parse completeness gate.** A successful parse marks `EnrichmentStatus.Enriched`
   even when essential fields resolved to NULL, and nothing downstream distinguishes
   "the site does not show this" from "we failed to extract this".

Any ONE of these alone would be defensible. Together they mean a field can stay NULL forever
with no signal — which is exactly what happened.

---

## 2. Full chain for `budget` (same shape for the other detail fields)

### Layer 1 — Schema (NULL allowed)

`runtime/MostaqlK.Runtime/Infrastructure/Database/Migrations/0001_initial_schema.sql:6-23`

```sql
CREATE TABLE IF NOT EXISTS projects (
    project_id INTEGER PRIMARY KEY,
    title TEXT NOT NULL,
    url TEXT NOT NULL,
    ...
    budget TEXT,               -- nullable
    delivery_days INTEGER,     -- nullable
    project_status TEXT,       -- nullable
    ...
    enrichment_status TEXT NOT NULL DEFAULT 'Pending',
    discovered_at TEXT NOT NULL,
    enriched_at TEXT
);
```

Only `title`, `url`, `is_unread`, `enrichment_status`, `discovered_at` are `NOT NULL`.
Every detail column is nullable because phase-1 (discovery) legitimately lacks them.
Later migrations only `ADD COLUMN` (all nullable): `0004 executor_name`, `0005 client_meta`,
`0009 project_type/renewal_period`, `0010 enrichment_error*`.

### Layer 2 — Domain model (NULL allowed)

`capabilities/MostaqlK.Capabilities/Models/ProjectDetails.cs:25,41,43`

```csharp
public NonEmptyString? Budget { get; set; }
public DurationDays?     DeliveryDays { get; set; }
public NonEmptyString?   ProjectStatus { get; set; }
```

`ProjectDetails` is documented as "Fully enriched project" yet carries nullable essentials —
the type cannot express "enriched but missing budget" as an invalid state.

### Layer 3 — Parser (NULL produced silently)

`sources/MostaqlK.Sources.Mostaql/Parsing/DetailParser.cs`

- `:255` `Budget = ToNonEmpty(fields.GetValueOrDefault(FieldKey.Budget)?.Value)` — NULL when
  the field-resolution map has no entry, the value is empty, or `NonEmptyString.TryFrom` fails.
- `:258` `DeliveryDays = deliveryDays is > 0 ? ... : null` — NULL when `ParseLeadingInt`
  fails or yields ≤ 0. **Including the legitimate case**: recurring contracts («عقد متجدد»)
  have no «مدة التنفيذ» row by site design; the «يتجدد كل» row replaces it (`:195-207`).
- `:259` `ProjectStatus = ToNonEmpty(...)` — same silent-null path.

Field resolution itself (`:69-133`) tries structural selector → sanity check →
`FieldInferenceEngine` fallback → cross-validation. Any stage can yield NULL; mismatches are
recorded in `FieldProvenance`/`Mismatches` for drift detection but **nothing rejects the
result**. Label-absence guards (`:135-151`) only null *inference-sourced* values for
completed-only owner fields — budget/status/duration have no equivalent "label must be
present" enforcement.

`:267` `EnrichmentStatus = EnrichmentStatus.Enriched` is set **unconditionally** — a page
that yields a title and nothing else is still "Enriched".

Nafezly is slightly better: `NafezlyDetailParser.cs:202-203` computes
`hasAnyCoreFact = budget is not null || projectStatus is not null || proposalNum > 0 || deliveryDays is not null`
and marks `Failed` otherwise. But `proposalNum > 0` alone satisfies it, so a page missing
budget AND status still passes as Enriched.

### Layer 4 — Store (NULL written, and NULL can erase good data)

`runtime/MostaqlK.Runtime/Infrastructure/Database/ProjectRepository.cs`

- **Summary upsert (discovery)** `:123-125` — `COALESCE(excluded.x, projects.x)`: a listing
  write NEVER erases a known value with NULL. Correct.
- **Details upsert (enrichment)** `:268-271` — `budget = excluded.budget`,
  `delivery_days = excluded.delivery_days`, `project_type`, `renewal_period`,
  `executor_name`, `owner_id`, `description` are **unconditional overwrites**. A successful
  re-enrichment that parses NULL **erases a previously stored value**.
- `project_status` is the only guarded column, and only on the admin path:
  `AdminIngestionStore.cs:1449` uses `PreserveExistingStatus`
  (`COALESCE(excluded.project_status, projects.project_status)`, `:216`), while the desktop
  `EnrichmentWorker.cs:264` uses the default `OverwriteStatus` (`:190-191`) — so the desktop
  path CAN erase a known status with NULL.

### Layer 5 — The incident (how NULLs actually shipped)

1. Discovery scraped listing pages → `ProjectSummary` rows inserted with NULL detail fields
   (by design), each queueing an `enrichment` work item
   (`AdminIngestionStore.UpsertEnrichmentWorkAsync`, `:1381`).
2. Every enrichment attempt failed before parsing:
   - `SourceAccessPolicy.PrepareAsync` returned `INGEST-SESSION-001` for all Mostaql items
     because `NeedsSessionForFullEnrichment=true` was treated as a hard gate with no cookie —
     **190 recorded failures**, all 209 real projects stuck `enrichment_status='Pending'`.
   - Independently, `MostaqlFetcher`/`NafezlyFetcher` charged the per-source rate-limit gate
     wait against the 15s fetch timeout; at RPM 2 the spacing alone exceeded it on every
     redirect hop → `HTTP-003` timeouts even after the policy fix.
3. With both fixed (admin 1.0.5, commit `554182c`), anonymous enrichment started landing real
   values — first verified row: budget `'$100.00'`, status `'مفتوح'`, owner stats, 5 skills.

**Nothing alerted during the outage**: `Pending` is a normal state, the backlog grew silently,
and the parity audit was the first thing to surface the 0% fill rates.

---

## 3. Per-column verdict — may this field EVER be NULL?

| Column | Site guarantee | Verdict |
|---|---|---|
| `title` | always rendered; parser throws `MissingTitle` if absent | enforced (exception, not NULL) |
| `url` | always rendered | must-never-be-null (schema NOT NULL) |
| `client_name` | owner block always present | must-never-be-null post-enrichment |
| `publish_time_number` / `publish_time_text` | listing always shows relative time | must-never-be-null post-discovery |
| `proposal_count` / `proposal_count_text` | listing always shows count | must-never-be-null post-discovery |
| `description` | listing/detail always carry it | must-never-be-null post-discovery (empty-string guard exists) |
| `budget` | «الميزانية»/range row always on detail page (both sites) | **must-never-be-null post-enrichment — currently unprotected** |
| `project_status` | «حالة المشروع» row always on detail page | **must-never-be-null post-enrichment — currently unprotected** |
| `delivery_days` | present EXCEPT mostaql recurring contracts («يتجدد كل» replaces it) | legitimately-nullable, conditional on `project_type`/`renewal_period` |
| `project_type`, `renewal_period` | conditional rows by project kind | legitimately-nullable |
| `executor_name` | only on awarded nafezly projects | legitimately-nullable |
| `client_meta` | mostaql owner job title IS on page (parser gap O-4); nafezly = owner country | should-be-filled; currently 0% both platforms |
| `owner_id` | owner block always carries id | must-never-be-null post-enrichment |
| `enriched_at` | only when enrichment succeeds | legitimately-nullable |
| `enrichment_error`, `enrichment_error_at` | diagnostics | legitimately-nullable |
| `is_unread` | dead column — always 1 | schema smell, unrelated |

---

## 4. The four NULL-entry mechanisms found

1. **Phase-1 insert** — discovery writes NULLs by design (protected by COALESCE on re-write).
2. **Parser silent-null** — any resolution failure yields NULL with no rejection; Mostaql marks
   the result `Enriched` unconditionally.
3. **Details-upsert clobber** — `budget = excluded.budget` (and friends) overwrite unconditionally,
   so a degraded re-parse erases known-good values. Asymmetric with the summary path.
4. **Policy gap** — `NeedsSessionForFullEnrichment` was enforced as "all-or-nothing": no
   session → zero enrichment, including fields that are public. (Fixed in 1.0.5 for the
   access gate; the *detection* gap remains — see below.)

## 5. What would actually prevent recurrence

- **Post-parse completeness check** in the enrichment path: for sources whose detail page
  contract guarantees a field (mostaql/nafezly `budget`, `project_status`, `client_name`),
  a NULL after successful fetch+parse should mark the item `Failed`/retryable or record a
  `field_drift_events` row — not silently persist NULL under `Enriched`.
- **Extend Nafezly's `hasAnyCoreFact` idea into a per-field required-set** driven by
  `ParseProfile`/`SourceCapabilities`, so each source declares which fields are contractual.
- **COALESCE-guard the details upsert** for `budget`, `delivery_days`, `project_type`,
  `renewal_period`, `executor_name`, `owner_id` the same way `project_status` already is on
  the admin path — and reconcile the desktop `OverwriteStatus` default.
- **Alerting**: enrichment backlog age / Pending-count thresholds surfaced in admin (the
  audit caught this; nothing in the app did).
- `delivery_days` stays nullable but should be validated as a *pair*: NULL is only coherent
  when `project_type` indicates a recurring contract.
