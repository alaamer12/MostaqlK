# Field Nullability Traceback — why `budget`/`delivery_days`/`project_status` can be NULL

Date: 2026-12-12 · Branch: `feat/gate0-parity-audit-and-ocp-core` · Trigger: live DB showed
`budget`, `delivery_days`, `project_status` at 0% fill for all 209 real Mostaql projects.

This document traces every layer that lets a business-essential field be NULL, reconstructs
the incident that produced the observed NULLs, and classifies every `projects` column by
whether NULL is ever legitimate.

> **Reading note:** sections 1–4 describe the code **as it was before the 1.0.6 hardening**
> (present-tense statements like "is set unconditionally" refer to that pre-fix state).
> Section 5 lists what was implemented in 1.0.6, section 5b the database-level enforcement
> added in 1.0.7, section 5c the type-level hardening added in 1.0.8; the "Still open"
> subsection lists what remains.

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
- `project_status` is guarded on **both** write paths:
  `AdminIngestionStore.cs:1449` and the convenience overload used by the desktop
  `EnrichmentWorker.cs:264` (`ProjectRepository.cs:190-191`) both resolve to
  `PreserveExistingStatus` (`COALESCE(excluded.project_status, projects.project_status)`,
  `:216`). `ProjectDetailsWritePolicy.OverwriteStatus` existed in the enum with **no
  callers** — verified by repo-wide search — and has since been **removed entirely**
  (1.0.6): `project_status` is now unconditionally `COALESCE(incoming, stored)` on every
  details upsert, so no caller can ever opt into erasing a known status with NULL.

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
| `budget` | «الميزانية»/range row always on detail page (both sites) | **must-never-be-null post-enrichment — enforced by RequiredDetailFields gate (1.0.6)** |
| `project_status` | «حالة المشروع» row always on detail page | **must-never-be-null post-enrichment — enforced by RequiredDetailFields gate (1.0.6)** |
| `delivery_days` | present EXCEPT mostaql recurring contracts («يتجدد كل» replaces it) | legitimately-nullable, conditional on `project_type`/`renewal_period` |
| `project_type`, `renewal_period` | conditional rows by project kind | legitimately-nullable |
| `executor_name` | only on awarded nafezly projects | legitimately-nullable |
| `client_meta` | mostaql owner job title IS on page; nafezly = owner country | should-be-filled; **extracted on both platforms since 1.0.6** (mostaql `meta_items` profession link; nafezly `fa-map-marker-alt` owner sub-line) |
| `owner_id` | owner block always carries id | must-never-be-null post-enrichment |
| `enriched_at` | only when enrichment succeeds | legitimately-nullable |
| `enrichment_error`, `enrichment_error_at` | diagnostics | legitimately-nullable |
| `is_unread` | dead column — always 1 | schema smell, unrelated |

---

## 4. The five NULL-entry mechanisms found

1. **Phase-1 insert** — discovery writes NULLs by design (protected by COALESCE on re-write).
2. **Parser silent-null** — any resolution failure yields NULL with no rejection; Mostaql marks
   the result `Enriched` unconditionally.
3. **Details-upsert clobber** — `budget = excluded.budget` (and friends) overwrite unconditionally,
   so a degraded re-parse erases known-good values. Asymmetric with the summary path.
4. **Policy gap** — `NeedsSessionForFullEnrichment` was enforced as "all-or-nothing": no
   session → zero enrichment, including fields that are public. (Fixed in 1.0.5 for the
   access gate; the *detection* gap remains — see below.)
5. **Inference fabrication (found during the 1.0.6 fix, worse than NULL)** — the
   structural→sanity→`FieldInferenceEngine` fallback had **no confidence floor and no
   provenance restriction**: every field always received *some* inference winner. Verified
   live on fixtures: removing the «الميزانية» row still produced `budget='5.0'` at confidence
   0.04 (a rating mis-latch) on mostaql and `budget='25$'` at confidence **0.94** on nafezly
   (a *related-service card* price in the sidebar — high confidence, wrong fact). A guessed
   budget is more dangerous than a NULL one: it flows into economics/band capabilities as
   if it were real.

## 5. What prevents recurrence — implemented in 1.0.6

- **`ParseProfile.RequiredDetailFields`** (`capabilities/.../Parsing/ParseProfile.cs:69-90`):
  each source declares the fields its detail card contractually renders — mostaql
  `[budget, project_status, duration]`, nafezly `[project_status, budget, duration]`.
- **Contract gate in both parsers** (`DetailParser.cs`, `NafezlyDetailParser.cs`): unresolved
  required field or blank owner name ⇒ `EnrichmentStatus.Failed` with `EnrichedAt = null`,
  never Enriched-with-nulls. Mostaql exempts `duration` when the «يتجدد كل» renewal label is
  present (recurring contracts have no «مدة التنفيذ» row by site design).
- **Anchored-provenance rule**: an `ExtractionPath.Inference`-sourced resolution of a
  required field is downgraded to absent before the gate runs — inference remains available
  for optional fields (rename/drift recovery) but can never satisfy the contract. This kills
  mechanism 5 for contractual fields.
- **COALESCE-guarded details upsert** (`ProjectRepository.UpsertDetailsAsync`): `budget`,
  `project_type`, `renewal_period`, `delivery_days`, `executor_name`, `owner_id` now keep the
  stored value when the new parse yields NULL; `client_name` keeps it on empty/NULL. A
  degraded re-parse can no longer erase known-good data (mechanism 3). `enriched_at` keeps the
  last success timestamp via COALESCE.
- **`EnrichmentBacklogHealthCheck`** (admin `/health`): degrades when `enrichment` work items
  sit `pending`/`retryable` > 30 min — surfaces the silent-backlog failure mode that hid the
  whole 1.0.5 incident (mechanism 4's detection gap).
- **`ProjectDetailsWritePolicy` removed**: `OverwriteStatus` was an unused enum member whose
  only effect was allowing `project_status = NULL` to erase a known value. The details upsert
  now always writes `COALESCE(incoming, stored)` — the footgun no longer exists.
- **Desktop failure stamping**: `EnrichmentWorker` now calls `MarkEnrichmentFailedAsync`
  with `ENRICH-003` (DetailsIncomplete, terminal) when the parser returns
  `EnrichmentStatus.Failed` — previously the upsert wrote `Failed` while clearing
  `enrichment_error`/`enrichment_error_at`, leaving an undiagnosable Failed row. This mirrors
  the admin commit path's `INGEST-ENRICH-002` stamping.

## 5b. Database-level enforcement — implemented in 1.0.7

The 1.0.6 layers all live in the application; a writer that bypasses
`ProjectRepository` (raw SQL, a future repository, a manual fix) could still persist an
Enriched-with-nulls row. Schema step 11 closes that:

- **`trg_projects_enriched_contract_ins` / `trg_projects_enriched_contract_upd`**
  (`Migrations/0011_add_enriched_contract_triggers.sql`, duplicated at the foot of
  `0000_bootstrap_v10.sql` because fresh installs record all migrations without executing
  them): `BEFORE INSERT`/`BEFORE UPDATE` triggers abort any write that would leave
  `enrichment_status='Enriched'` without `budget`, `project_status`, a non-empty
  `client_name`, `enriched_at`, and either `delivery_days` or `renewal_period` — the same
  contract the parsers enforce, now enforced by SQLite itself for every writer.
- **Surgical UPDATE scope**: the update trigger re-validates only when the row *enters*
  `Enriched` or a contract column actually changes (`IS NOT` comparisons). `is_unread`
  toggles, FTS refreshes, `enrichment_error` stamps, and unrelated writes never trip it;
  legacy rows are only forced to comply when enrichment data moves — and then they either
  heal (a complete re-parse passes) or fail loudly instead of silently persisting.
- **App-level mirror**: `ProjectRepository.InsertSummaryAsync`/`UpsertDetailsAsync` check
  the same contract before SQL runs and return `DB-005 ContractViolation` naming the
  missing field — a typed error instead of a raw `SQLITE_CONSTRAINT` abort. The
  `InsertIfMissing` summary INSERT now also persists `budget`/`delivery_days`/
  `project_status` (it previously dropped them, which would have made an Enriched summary
  unrepresentable through that policy).
- **Proof it works**: enabling the triggers immediately failed 51 admin tests whose
  fixtures wrote contract-impossible `Enriched` rows (null `client_name`, missing
  budget/delivery-days) — the fixtures were corrected to satisfy the contract, which is
  exactly the drift the triggers exist to catch.

## 5c. Type-level hardening — implemented in 1.0.8

Layers 1–3 enforce *presence*; they cannot stop a *shape-invalid* value — the live incident
row stored `project_status='1370.047'` (a float mis-latched from the wrong node) and every
layer above accepted it because the field was a plain `NonEmptyString`. 1.0.8 moves the
scraped detail attributes to Tier-2 brands so invalid shapes cannot be constructed at all:

- **`packages/MostaqlK.Types/Brands/ScrapedDetailBrands.cs`** adds six brands over
  `NonEmptyString`, each with a `CanonicalBrandJsonConverter<T>` (wire format unchanged —
  still a flat JSON string): `BudgetText`, `ProjectStatusText`, `ProjectTypeText`,
  `RenewalPeriodText`, `ClientMetaText`, `PersonName`. All are trimmed, non-empty, and
  length-capped (60 chars for categorical labels, 120 for text values); the four
  vocabulary fields (`ProjectStatusText`, `ProjectTypeText`, `RenewalPeriodText`,
  `PersonName`) additionally require at least one Unicode letter — a status is site
  vocabulary, never a bare number, so `'1370.047'` fails `TryFrom`/`From` at compile-adjacent
  creation time.
- **Models**: `ProjectDetails.Budget/ProjectType/RenewalPeriod/ProjectStatus/ClientMeta/
  ExecutorName` and `ProjectSummary.Budget/ProjectStatus/ClientMeta` are now the brands
  (`DurationDays` was already branded). `Owner.Name`/`ClientName` stay `PlainString` — the
  empty-string "no owner recorded" sentinel is a deliberate model choice, not scraped
  free text.
- **Single creation point**: `MostaqlK.Core.Parsing.ScrapedText` coerces `PlainString?`
  parser output into the brands; shape-invalid captures become `null` (absent), never an
  exception and never a leaked value. All three producers route through it
  (`DetailParser`, `NafezlyDetailParser`, `NafezlyListingParser`); readers (`RowMaps`)
  re-validate stored strings through `TryFrom`, so even a legacy corrupt row degrades to
  absent on read instead of re-entering the model.
- **Gate alignment**: both detail parsers' contract gates now treat "brand coercion
  failed" as unresolved for `budget`/`project_status` — a mis-latched status marks the
  parse `Failed` at the parser instead of reaching the repository's `DB-005` guard and
  poison-retrying. `FieldCatalog` resolvers unwrap `.Primitive` for display.
- **Proof**: `TypingBrandsTests.Scraped_detail_brands_reject_shape_invalid_captures_and_
  roundtrip_json` pins the letter invariant, length caps, Arabic vocabulary, and JSON
  round-trips; `TypingTiersGate` forced the length caps onto Tier-1 `PositiveInt` (no raw
  `int` on Brands member signatures).

## 5d. Canonical project-URL contract — implemented in 1.0.9

The same incident family produced a second leak the presence contract could not see:
`https://mostaql.com/project/900002` — a **slugless** address (`/project/{id}` with no
`-{slug}`) stored as the project's canonical URL. Root cause: `BuildProjectUrl(id)` builds
the slugless *fetch* address (the sites redirect it server-side), and both `EnrichAsync`
implementations overwrote the page-declared canonical link with it before storing.

- **Brands** (`UrlBrands.cs`): `UrlSlug` — one slug segment, Unicode letters/numbers any
  script, `-_.~`, well-formed `%XX` triplets, ≤1024 chars, ≥1 letter/digit;
  `CanonicalProjectUrl` — absolute HTTP/HTTPS with path exactly `/project/{digits}-{slug}`.
- **Generation**: `SlugGenerator.TryFromTitle` (`Core/Formatting`) + `ISourceDescriptor.
  BuildCanonicalProjectUrl(id, title)` — the single construction point per source.
- **Write paths**: enrichment keeps the parser's canonical link when valid, else rebuilds
  from the parsed title; listing parsers rebuild non-canonical hrefs from id+title.
- **DB layer**: schema v12 `trg_projects_url_shape_ins`/`_upd` reject non-canonical URLs
  on real source hosts (fixture hosts exempt; UPDATE re-validates only on url/source
  change). Live `admin_live.db` verified: v12, zero violations after healing 43 slugless
  rows and removing 120 fixture-pollution rows (+1,142 orphans, FTS resynced).
- **Proof**: `TypingBrandsTests.Canonical_project_url_and_slug_brands_reject_non_
  canonical_shapes`, `CONTRACTS.md` C-015.

### Still open

- **`client_meta` extraction shipped in 1.0.6**: mostaql resolves the owner card's
  `meta_items` profession link («مدير تنفيذي» → `/freelancers/{profession}`); nafezly
  resolves the `fa-map-marker-alt` country sub-line in the owner person block. The column
  was already plumbed end-to-end (model → both upserts with COALESCE guards → detail
  readers → `SourceFeedStore`/`AdminIngestionStore` → MAUI card + analytics projection);
  only the parser extraction was missing. Semantic mismatch stands — same column carries
  job-title (mostaql) vs country (nafezly) — recorded as a parity finding, not a bug.
- **Global inference confidence floor**: optional fields can still receive low-confidence
  guesses (mechanism 5 persists outside `RequiredDetailFields`). A floor in
  `FieldInferenceEngine.ResolveFields` would fix it repo-wide but needs drift-recovery
  testing first — deferred deliberately.
- **Failed-enrichment recovery**: a terminal parse `Failed` only re-queues when discovery
  sees the project as new/reopened, or when a lifecycle recheck refetches the page. Projects
  already `Settled` with a Failed enrichment stay Failed until manually re-queued — there is
  no admin retry action yet (desktop stamps `ENRICH-003`, admin stamps `INGEST-ENRICH-002`,
  so Failed rows are at least diagnosable on both paths).
