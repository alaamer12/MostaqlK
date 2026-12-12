-- Enriched-contract enforcement at the database layer.
--
-- A projects row may only carry enrichment_status = 'Enriched' when every field the
-- detail contract requires is present: budget, project_status, a non-empty client_name,
-- enriched_at, and either delivery_days or renewal_period (mostaql recurring contracts
-- legitimately have no «مدة التنفيذ» row — «يتجدد كل» replaces it). Discovery rows stay
-- 'Pending' and parser-rejected rows stay 'Failed', so they are unaffected.
--
-- The UPDATE trigger re-validates only when the row enters 'Enriched' or a contract
-- column actually changes — unrelated writes (is_unread, FTS refreshes, diagnostics)
-- never trip it, and legacy rows are only forced to comply when enrichment data moves.

CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_ins
BEFORE INSERT ON projects
WHEN NEW.enrichment_status = 'Enriched'
 AND (NEW.budget IS NULL
      OR NEW.project_status IS NULL
      OR NEW.client_name IS NULL OR NEW.client_name = ''
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL))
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
      OR NEW.enriched_at IS NOT OLD.enriched_at)
 AND (NEW.budget IS NULL
      OR NEW.project_status IS NULL
      OR NEW.client_name IS NULL OR NEW.client_name = ''
      OR NEW.enriched_at IS NULL
      OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL))
BEGIN
    SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
END;
