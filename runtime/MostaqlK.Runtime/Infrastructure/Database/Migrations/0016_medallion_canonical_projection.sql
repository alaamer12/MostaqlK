-- Medallion canonical projection (ADR-0023): polymorphic shape columns on the
-- Silver `projects` table, shape-consistent Enriched-contract triggers, and
-- retirement of the source-hardcoded URL triggers (those move into each
-- source's own Bronze schema module).
--
-- Shape vocabularies are owned by MostaqlK.Types.Brands.CanonicalShapeBrands:
--   budget_shape          exact | range | hourly_range | qualitative | unset | unknown
--   duration_shape        exact_days | range_days | recurring | bucket | unset | unknown
--   client_identity_state named | anonymous | auth_gated | unknown
--
-- Honest absence is first-class: 'unset' budget, 'bucket' duration,
-- 'anonymous'/'auth_gated' client identity are stored facts, never fabricated
-- placeholders. 'unknown' means the shape could not be determined (legacy rows
-- backfilled below stay 'unknown' where no honest derivation exists).

ALTER TABLE projects ADD COLUMN budget_shape TEXT NOT NULL DEFAULT 'unknown'
    CHECK (budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative', 'unset', 'unknown'));
ALTER TABLE projects ADD COLUMN budget_min REAL;
ALTER TABLE projects ADD COLUMN budget_max REAL;
ALTER TABLE projects ADD COLUMN budget_currency TEXT;
ALTER TABLE projects ADD COLUMN duration_shape TEXT NOT NULL DEFAULT 'unknown'
    CHECK (duration_shape IN ('exact_days', 'range_days', 'recurring', 'bucket', 'unset', 'unknown'));
ALTER TABLE projects ADD COLUMN client_identity_state TEXT NOT NULL DEFAULT 'unknown'
    CHECK (client_identity_state IN ('named', 'anonymous', 'auth_gated', 'unknown'));
ALTER TABLE projects ADD COLUMN bronze_synced_at_utc TEXT;

-- ── Retire legacy Enriched-contract triggers BEFORE backfill ────────────────
-- Dropping these first prevents legacy enriched rows carrying the retired
-- fabrications ('Elharefa client' / 'Upwork client') from tripping the old
-- non-null client_name trigger during the backfill UPDATE statements below.
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_ins;
DROP TRIGGER IF EXISTS trg_projects_enriched_contract_upd;

-- ── Honest backfill of existing rows ────────────────────────────────────────
-- duration_shape is derivable from stored facts: a renewal_period row is a
-- recurring contract; delivery_days alone is an exact day count.
UPDATE projects SET duration_shape = 'recurring'
    WHERE renewal_period IS NOT NULL;
UPDATE projects SET duration_shape = 'exact_days'
    WHERE delivery_days IS NOT NULL AND renewal_period IS NULL;

-- client_identity_state: rows with a real stored name are 'named'; rows still
-- carrying the retired fabrications («Elharefa client» / «Upwork client») are
-- corrected to their honest state and the fabricated name is removed — the
-- display layer renders a localized label instead (ADR-0023 §retirements).
UPDATE projects SET client_identity_state = 'named'
    WHERE client_name IS NOT NULL AND client_name <> '';
UPDATE projects SET client_name = NULL, client_identity_state = 'auth_gated'
    WHERE client_name = 'Elharefa client';
UPDATE projects SET client_name = NULL, client_identity_state = 'anonymous'
    WHERE client_name = 'Upwork client';

-- ── Shape-coherence triggers ────────────────────────────────────────────────
-- Numeric budget bounds may only exist under a numeric shape, a bound pair
-- must be ordered, and a bound requires its currency. Enforced on both INSERT
-- and UPDATE for every row (not only Enriched) so Pending rows cannot smuggle
-- incoherent shapes either.

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_min IS NOT NULL OR NEW.budget_max IS NOT NULL OR NEW.budget_currency IS NOT NULL)
 AND (NEW.budget_shape IS NULL OR NEW.budget_shape NOT IN ('exact', 'range', 'hourly_range'))
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds require a numeric budget_shape');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_min IS NOT NULL OR NEW.budget_max IS NOT NULL OR NEW.budget_currency IS NOT NULL)
 AND (NEW.budget_shape IS NULL OR NEW.budget_shape NOT IN ('exact', 'range', 'hourly_range'))
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds require a numeric budget_shape');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_order_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_min IS NOT NULL AND NEW.budget_max IS NOT NULL AND NEW.budget_min > NEW.budget_max)
    OR (NEW.budget_min IS NOT NULL AND NEW.budget_currency IS NULL)
    OR (NEW.budget_max IS NOT NULL AND NEW.budget_currency IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds must be ordered and carry a currency');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_bounds_order_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_min IS NOT NULL AND NEW.budget_max IS NOT NULL AND NEW.budget_min > NEW.budget_max)
    OR (NEW.budget_min IS NOT NULL AND NEW.budget_currency IS NULL)
    OR (NEW.budget_max IS NOT NULL AND NEW.budget_currency IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget bounds must be ordered and carry a currency');
END;

-- A 'bucket' duration is a label, not a day count: delivery_days must stay
-- NULL under it so analytics never mistakes a bucket for days.
CREATE TRIGGER IF NOT EXISTS trg_projects_duration_bucket_ins
BEFORE INSERT ON projects
WHEN NEW.duration_shape = 'bucket' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: bucket duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_bucket_upd
BEFORE UPDATE ON projects
WHEN NEW.duration_shape = 'bucket' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: bucket duration must not carry delivery_days');
END;

-- An 'unset' duration explicitly declares no delivery days are known.
CREATE TRIGGER IF NOT EXISTS trg_projects_duration_unset_ins
BEFORE INSERT ON projects
WHEN NEW.duration_shape = 'unset' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: unset duration must not carry delivery_days');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_duration_unset_upd
BEFORE UPDATE ON projects
WHEN NEW.duration_shape = 'unset' AND NEW.delivery_days IS NOT NULL
BEGIN
    SELECT RAISE(ABORT, 'projects: unset duration must not carry delivery_days');
END;

-- Withheld client identities ('anonymous' / 'auth_gated') must not carry a
-- fabricated or stale client_name.
CREATE TRIGGER IF NOT EXISTS trg_projects_client_identity_ins
BEFORE INSERT ON projects
WHEN NEW.client_identity_state IN ('anonymous', 'auth_gated')
 AND NEW.client_name IS NOT NULL AND NEW.client_name <> ''
BEGIN
    SELECT RAISE(ABORT, 'projects: withheld client identity must not carry client_name');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_client_identity_upd
BEFORE UPDATE ON projects
WHEN NEW.client_identity_state IN ('anonymous', 'auth_gated')
 AND NEW.client_name IS NOT NULL AND NEW.client_name <> ''
BEGIN
    SELECT RAISE(ABORT, 'projects: withheld client identity must not carry client_name');
END;

-- The budget text and its declared shape must agree: 'unset' carries no text,
-- every other explicit shape carries the display string it describes. 'unknown'
-- is exempt — it means the shape was never determined.
CREATE TRIGGER IF NOT EXISTS trg_projects_budget_shape_text_ins
BEFORE INSERT ON projects
WHEN (NEW.budget_shape = 'unset' AND NEW.budget IS NOT NULL)
    OR (NEW.budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative') AND NEW.budget IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget text and budget_shape are incoherent');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_budget_shape_text_upd
BEFORE UPDATE ON projects
WHEN (NEW.budget_shape = 'unset' AND NEW.budget IS NOT NULL)
    OR (NEW.budget_shape IN ('exact', 'range', 'hourly_range', 'qualitative') AND NEW.budget IS NULL)
BEGIN
    SELECT RAISE(ABORT, 'projects: budget text and budget_shape are incoherent');
END;

-- ── Shape-consistent Enriched contract (replaces migration-0011 triggers) ───
-- Same re-validation discipline as before: INSERT validates Enriched rows;
-- UPDATE re-validates only when the row enters 'Enriched' or a contract column
-- actually changes. The contract is now shape-aware:
--   * budget        — required unless budget_shape = 'unset' (honest absence)
--   * client_name   — required unless client_identity_state is 'anonymous'
--                     or 'auth_gated' (identity honestly withheld upstream)
--   * duration      — satisfied by delivery_days, renewal_period, or an honest
--                     duration_shape of 'recurring' | 'bucket' | 'unset'
--   * project_status / enriched_at — still unconditionally required.

CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_ins
BEFORE INSERT ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND ((NEW.budget IS NULL AND COALESCE(NEW.budget_shape, 'unknown') <> 'unset')
      OR NEW.project_status IS NULL
      OR ((NEW.client_name IS NULL OR NEW.client_name = '')
          AND COALESCE(NEW.client_identity_state, 'unknown') NOT IN ('anonymous', 'auth_gated'))
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL
          AND COALESCE(NEW.duration_shape, 'unknown') NOT IN ('recurring', 'bucket', 'unset')))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
END;

CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_upd
BEFORE UPDATE ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND (OLD.enrichment_status IS NOT 'Enriched'
      OR NEW.budget IS NOT OLD.budget
      OR NEW.project_status IS NOT OLD.project_status
      OR NEW.delivery_days IS NOT OLD.delivery_days
      OR NEW.renewal_period IS NOT OLD.renewal_period
      OR NEW.client_name IS NOT OLD.client_name
      OR NEW.enriched_at IS NOT OLD.enriched_at
      OR NEW.budget_shape IS NOT OLD.budget_shape
      OR NEW.client_identity_state IS NOT OLD.client_identity_state
      OR NEW.duration_shape IS NOT OLD.duration_shape)
 AND ((NEW.budget IS NULL AND COALESCE(NEW.budget_shape, 'unknown') <> 'unset')
      OR NEW.project_status IS NULL
      OR ((NEW.client_name IS NULL OR NEW.client_name = '')
          AND COALESCE(NEW.client_identity_state, 'unknown') NOT IN ('anonymous', 'auth_gated'))
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL
          AND COALESCE(NEW.duration_shape, 'unknown') NOT IN ('recurring', 'bucket', 'unset')))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
END;

-- ── Retire source-hardcoded URL triggers ────────────────────────────────────
-- The mostaql/nafezly /project/{id}-{slug} shape check is source-owned domain
-- knowledge; it now lives in each source's Bronze ISchemaModule (ADR-0023).
DROP TRIGGER IF EXISTS trg_projects_url_shape_ins;
DROP TRIGGER IF EXISTS trg_projects_url_shape_upd;
