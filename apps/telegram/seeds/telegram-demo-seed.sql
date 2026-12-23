-- Demo/staging seed for telegram.sv1.db (module telegram.bot v1).
-- Apply AFTER the schema exists (run the bot once, or apply TelegramBotSchemaModule
-- via SchemaMigrationRunner). Idempotent: INSERT OR IGNORE / ON CONFLICT DO NOTHING.
--
-- Demo chat_id 100200300 simulates an active subscriber who picked mostaql + design.
-- Three cached projects + pending ledger rows let the delivery worker fire alerts
-- immediately against a fake or real transport.

INSERT OR IGNORE INTO telegram_subscribers
    (chat_id, display_name, language_tag, state, onboarding_step, row_version, created_at_utc, updated_at_utc)
VALUES
    (100200300, 'Demo Subscriber', 'ar', 'active', 'complete', 1,
     '2026-12-20T00:00:00.0000000+00:00', '2026-12-20T00:00:00.0000000+00:00');

INSERT OR IGNORE INTO telegram_subscriber_sources (chat_id, source_id) VALUES (100200300, 'mostaql');
INSERT OR IGNORE INTO telegram_subscriber_categories (chat_id, category_slug) VALUES (100200300, 'design');

INSERT OR IGNORE INTO telegram_cached_projects
    (source_id, site_project_id, title, description, category_slug,
     budget_text, budget_min, budget_max, currency_iso, proposal_count,
     duration_text, owner_rating, url, published_at_utc, cached_at_utc)
VALUES
    ('mostaql', '9001', 'تصميم تطبيق توصيل طعام',
     'نحتاج مصمم UI/UX لتطبيق توصيل طعام. يتضمن شاشات رئيسية وملف مستخدم وتتبع طلب.',
     'design', '500 - 1500 SAR', '500', '1500', 'SAR', 12, '10 أيام', '4.9',
     'https://mostaql.com/project/9001-ecommerce-dashboard', '2026-12-22T10:00:00.0000000+00:00',
     '2026-12-22T12:00:00.0000000+00:00'),
    ('mostaql', '9002', 'Landing page for a SaaS product',
     'We need a conversion-focused landing page. English copy provided. Responsive design required.',
     'design', '$800', '800', '800', 'USD', 7, '5 days', '4.7',
     'https://mostaql.com/project/9002-mobile-app-ui', '2026-12-22T11:00:00.0000000+00:00',
     '2026-12-22T12:00:00.0000000+00:00'),
    ('mostaql', '9003', 'شعار وهوية بصرية لمطعم',
     'مطلوب شعار وهوية بصرية كاملة لمطعم جديد. Deliverables include logo, menu, and social templates.',
     'design', '300 - 900 SAR', '300', '900', 'SAR', 20, '14 يوم', '4.5',
     'https://mostaql.com/project/9003-api-integration', '2026-12-22T12:00:00.0000000+00:00',
     '2026-12-22T13:00:00.0000000+00:00');

INSERT OR IGNORE INTO telegram_cached_project_skills (source_id, site_project_id, skill_name) VALUES
    ('mostaql', '9001', 'ui-ux'), ('mostaql', '9001', 'figma'),
    ('mostaql', '9002', 'web-design'), ('mostaql', '9002', 'landing-page'),
    ('mostaql', '9003', 'branding'), ('mostaql', '9003', 'logo-design');

-- Pending deliveries for the demo subscriber (chat 100200300).
INSERT OR IGNORE INTO telegram_delivery_ledger
    (chat_id, source_id, site_project_id, status, attempt_count, created_at_utc)
VALUES
    (100200300, 'mostaql', '9001', 'pending', 0, '2026-12-22T12:30:00.0000000+00:00'),
    (100200300, 'mostaql', '9002', 'pending', 0, '2026-12-22T12:30:00.0000000+00:00'),
    (100200300, 'mostaql', '9003', 'pending', 0, '2026-12-22T12:30:00.0000000+00:00');
