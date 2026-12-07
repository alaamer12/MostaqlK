-- v8 -> v9: mostaql's recurring-contracts feature (live 2026-11-12) added two meta rows to the
-- project card: «نوع المشروع» (project_type: مبلغ ثابت / عقد متجدد) and «يتجدد كل»
-- (renewal_period: أسبوع / شهر / 3 أشهر, recurring projects only). Both are additive nullable
-- TEXT columns holding the scraped value verbatim; existing rows keep NULL until re-enriched.
ALTER TABLE projects ADD COLUMN project_type TEXT;
ALTER TABLE projects ADD COLUMN renewal_period TEXT;
