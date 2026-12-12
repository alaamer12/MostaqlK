# Field Inventory — everything the pipeline persists

Generated: 2026-12-12T13:07:35+00:00 · DB: `apps/admin/.data/admin_live.db`
Regenerate: `python tools/parity/field_inventory.py`

Fill % = non-null rows / total rows **attributed to that platform** (direct `source_id`, or via `projects.project_id` join). Samples show the top raw values actually stored.

> E2E fixture rows (`example.invalid` URLs, `Fixture%` owners) are excluded from every count — they are test seeds, not scrape evidence.

## `admin_project_state` (internal, 486 rows)

```
source_id:TEXT, site_project_id:INTEGER, first_observed_at_utc:TEXT, reopened_at_utc:TEXT, current_status:TEXT, current_proposal_count:INTEGER, tracking_state:TEXT, close_reason:TEXT, lane:INTEGER, scheduled_interval_min:REAL, unchanged_streak:INTEGER, reopened_count:INTEGER, missing_count:INTEGER, next_recheck_at_utc:TEXT, last_observed_at_utc:TEXT, last_error_code:TEXT
```

## `admin_schema_migrations` (internal, 6 rows)

```
version:INTEGER, applied_at_utc:TEXT
```

## `admin_source_state` (internal, 2 rows)

```
source_id:TEXT, next_discovery_at_utc:TEXT, discovery_lease_until_utc:TEXT, discovery_lease_token:TEXT, last_discovery_at_utc:TEXT, last_success_at_utc:TEXT, last_error_code:TEXT, auth_mode:TEXT, effective_rpm:REAL, cold_frozen_until_utc:TEXT
```

## `admin_work_items`

- `mostaql`: **470 rows**
- `nafezly`: **261 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `id` | INTEGER | 100% (470/470) | 100% (261/261) | 470 | `45`, `46`, `47` |
| `site_project_id` | INTEGER | 100% (470/470) | 100% (261/261) | 235 | `1244288`, `1252404`, `1254026` |
| `kind` | TEXT | 100% (470/470) | 100% (261/261) | 2 | `lifecycle`, `enrichment` |
| `status` | TEXT | 100% (470/470) | 100% (261/261) | 4 | `retryable`, `pending`, `processing` |
| `lane` | INTEGER | 100% (470/470) | 100% (261/261) | 3 | `1`, `2`, `3` |
| `due_at_utc` | TEXT | 100% (470/470) | 100% (261/261) | 366 | `2026-12-12T12:51:35.7333800+00:00`, `2026-12-11T17:59:22.2976865+00:00`, `2026-12-11T18:06:17.2963290+00:00` |
| `interval_minutes` | REAL | 100% (470/470) | 100% (261/261) | 68 | `2.0`, `703.6041267318922`, `565.3540490234756` |
| `attempt_count` | INTEGER | 100% (470/470) | 100% (261/261) | 6 | `0`, `1`, `5` |
| `lease_token` | TEXT | 0% (1/470) | 0% (0/261) | 1 | `44f5a0eb842f4aef92d1b50c5a46da12` |
| `lease_until_utc` | TEXT | 0% (1/470) | 0% (0/261) | 1 | `2026-12-12T13:00:12.8674297+00:00` |
| `last_error_code` | TEXT | 76% (359/470) | 43% (113/261) | 2 | `INGEST-SESSION-001`, `HTTP-003`, `HTTP-002` |
| `last_error_at_utc` | TEXT | 76% (359/470) | 43% (113/261) | 359 | `2026-12-12T12:56:03.3882526+00:00`, `2026-12-12T12:50:50.5823841+00:00`, `2026-12-12T12:49:50.6068091+00:00` |
| `created_at_utc` | TEXT | 100% (470/470) | 100% (261/261) | 200 | `2026-12-12T12:52:15.2249560+00:00`, `2026-12-12T12:51:35.7333800+00:00`, `2026-12-11T18:00:23.2224893+00:00` |
| `completed_at_utc` | TEXT | 0% (1/470) | 71% (185/261) | 185 | `2026-12-12T13:00:05.6988683+00:00`, `2026-12-12T13:03:33.6685629+00:00`, `2026-12-12T13:00:20.0657896+00:00` |

## `analytics_outbox_backfill` (internal, 1 rows)

```
id:INTEGER, completed_at_utc:TEXT
```

## `app_secrets` (internal, 0 rows)

```
key:TEXT, value:TEXT, updated_at:TEXT
```

## `archive_manifest` (internal, 0 rows)

```
id:TEXT, partition_name:TEXT, file_path:TEXT, row_count:INTEGER, byte_count:INTEGER, checksum:TEXT, created_at:TEXT, schema_version:INTEGER, from_utc:TEXT, to_utc:TEXT, source_count:INTEGER, project_count:INTEGER, high_water_snapshot_id:INTEGER, authoritative:INTEGER, verified_at_utc:TEXT
```

## `assets`


| column | type |  | distinct (max) | samples |
|---|---|---|---|
| `asset_id` | INTEGER |  | 0 | — |
| `project_id` | INTEGER |  | 0 | — |
| `file_name` | TEXT |  | 0 | — |
| `url` | TEXT |  | 0 | — |
| `raw_url` | TEXT |  | 0 | — |
| `local_path` | TEXT |  | 0 | — |
| `size_bytes` | INTEGER |  | 0 | — |
| `extension` | TEXT |  | 0 | — |
| `requires_auth` | INTEGER |  | 0 | — |
| `size_text` | TEXT |  | 0 | — |

## `audit_log` (internal, 0 rows)

```
id:TEXT, occurred_at:TEXT, administrator_id:TEXT, action:TEXT, target:TEXT, correlation_id:TEXT, payload_json:TEXT
```

## `discovery_backlog` (internal, 0 rows)

```
source_id:TEXT, project_id:INTEGER, discovered_at:DATETIME, retry_count:INTEGER, status:TEXT, last_error_code:TEXT, last_error_at:TEXT
```

## `field_drift_events`

- `mostaql`: **1 rows**

| column | type | mostaql fill% | distinct (max) | samples |
|---|---|---|---|---|
| `id` | INTEGER | 100% (1/1) | 1 | `1` |
| `site_project_id` | INTEGER | 100% (1/1) | 1 | `1297538` |
| `field_key` | TEXT | 100% (1/1) | 1 | `budget` |
| `expected_shape` | TEXT | 100% (1/1) | 1 | `Range` |
| `observed_shape` | TEXT | 100% (1/1) | 1 | `Exact` |
| `extraction_path` | TEXT | 100% (1/1) | 1 | `Structural` |
| `quality_status` | TEXT | 100% (1/1) | 1 | `inferred_drift` |
| `failure_code` | TEXT | 100% (1/1) | 1 | `DRIFT_SHAPE_CHANGED` |
| `note` | TEXT | 100% (1/1) | 1 | `Expected Range, observed Exact; recovered via Structural` |
| `raw_snippet` | TEXT | 100% (1/1) | 1 | `$100.00` |
| `observed_at_utc` | TEXT | 100% (1/1) | 1 | `2026-12-12T13:00:05.9606124+00:00` |

## `ingestion_outbox` (internal, 79084 rows)

```
sequence:INTEGER, event_id:TEXT, source_id:TEXT, event_type:TEXT, aggregate_key:TEXT, payload_json:TEXT, created_at:TEXT, processed_at:TEXT, attempts:INTEGER, last_error_code:TEXT
```

## `job_runs` (internal, 5616 rows)

```
logical_run_key:TEXT, kind:TEXT, source_id:TEXT, hangfire_job_id:TEXT, fence_token:TEXT, status:TEXT, created_at_utc:TEXT, started_at_utc:TEXT, finished_at_utc:TEXT, error_code:TEXT, items_processed:INTEGER
```

## `lifecycle_events`

- `mostaql`: **4 rows**
- `nafezly`: **2275 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `event_id` | INTEGER | 100% (4/4) | 100% (2275/2275) | 2275 | `2640`, `2642`, `2648` |
| `site_project_id` | INTEGER | 100% (4/4) | 100% (2275/2275) | 110 | `1297429`, `1297538`, `1297569` |
| `project_id` | INTEGER | 100% (4/4) | 100% (2275/2275) | 110 | `1297572`, `1297569`, `1297538` |
| `event_type` | TEXT | 100% (4/4) | 100% (2275/2275) | 4 | `failed`, `enriched`, `rechecked` |
| `previous_status` | TEXT | 0% (0/4) | 100% (2275/2275) | 5 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `new_status` | TEXT | 25% (1/4) | 100% (2275/2275) | 5 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `previous_state` | TEXT | 100% (4/4) | 100% (2275/2275) | 3 | `Active`, `مكتمل`, `PostCloseAudit` |
| `new_state` | TEXT | 100% (4/4) | 100% (2275/2275) | 3 | `Active`, `PostCloseAudit`, `مكتمل` |
| `evidence_token` | TEXT | 100% (4/4) | 100% (2275/2275) | 2157 | `c95bc8cdfc4b4a3589c1529aba1e42cb`, `a6dfe9b73f664b93a26ceef4a4664f69`, `76b1624ebabb4848825b232fdece46a6` |
| `observed_at_utc` | TEXT | 100% (4/4) | 100% (2275/2275) | 2275 | `2026-12-12T12:59:01.7676130+00:00`, `2026-12-12T12:56:03.3882526+00:00`, `2026-12-12T12:50:50.5823841+00:00` |
| `error_code` | TEXT | 75% (3/4) | 60% (1376/2275) | 3 | `HTTP-003`, `HTTP-002`, `HTTP-001` |

## `owners`

- `mostaql`: **1 rows**
- `nafezly`: **82 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `owner_id` | INTEGER | 100% (1/1) | 100% (82/82) | 82 | `85533169`, `1000064546001`, `1000065085091` |
| `name` | TEXT | 100% (1/1) | 100% (82/82) | 82 | `Yo G.`, `يونس جمال`, `منار منار` |
| `profile_url` | TEXT | 0% (0/1) | 0% (0/82) | 0 | — |
| `avatar_url` | TEXT | 0% (0/1) | 99% (81/82) | 67 | `/site_images/user.png`, `https://nafezly-production.fra1.cdn.digitaloceanspaces.com/…`, `https://nafezly-production.fra1.cdn.digitaloceanspaces.com/…` |
| `rating` | REAL | 0% (0/1) | 0% (0/82) | 0 | — |
| `completed_projects_count` | INTEGER | 0% (0/1) | 0% (0/82) | 0 | — |
| `hiring_rate_percent` | REAL | 100% (1/1) | 0% (0/82) | 1 | `0.0` |
| `registered_at` | TEXT | 100% (1/1) | 0% (0/82) | 1 | `14 نوفمبر 2026` |
| `open_projects_count` | INTEGER | 100% (1/1) | 0% (0/82) | 1 | `1` |
| `in_progress_projects_count` | INTEGER | 100% (1/1) | 0% (0/82) | 1 | `0` |
| `ongoing_communications_count` | INTEGER | 100% (1/1) | 0% (0/82) | 1 | `0` |
| `last_seen_at` | TEXT | 100% (1/1) | 100% (82/82) | 82 | `2026-12-12T13:00:05.6988683+00:00`, `2026-12-12T13:03:33.6685629+00:00`, `2026-12-12T13:00:20.0657896+00:00` |

## `performers`

- `mostaql`: **12 rows**
- `nafezly`: **1244 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `performer_key` | TEXT | 100% (12/12) | 100% (1244/1244) | 1244 | `performer-1`, `performer-10`, `performer-11` |
| `display_name` | TEXT | 100% (12/12) | 100% (1244/1244) | 1178 | `Synthetic Performer 9`, `Synthetic Performer 8`, `Synthetic Performer 7` |
| `profile_url` | TEXT | 100% (12/12) | 0% (0/1244) | 12 | `https://example.invalid/u/performer-9`, `https://example.invalid/u/performer-8`, `https://example.invalid/u/performer-7` |
| `avatar_url` | TEXT | 0% (0/12) | 0% (0/1244) | 0 | — |
| `rating` | REAL | 83% (10/12) | 0% (0/1244) | 7 | `5.0`, `4.8`, `4.7` |
| `completed_projects_count` | INTEGER | 100% (12/12) | 0% (0/1244) | 12 | `40`, `37`, `34` |
| `completion_rate` | REAL | 100% (12/12) | 0% (0/1244) | 5 | `0.86`, `0.82`, `0.94` |
| `live_presence` | TEXT | 100% (12/12) | 0% (0/1244) | 2 | `recent`, `online` |
| `last_seen_at` | TEXT | 100% (12/12) | 100% (1244/1244) | 84 | `2026-12-05T15:30:43.000000Z`, `2026-12-05T15:15:43.000000Z`, `2026-12-05T15:00:43.000000Z` |
| `fields_json` | TEXT | 100% (12/12) | 0% (0/1244) | 2 | `{"badge": "standard"}`, `{"badge": "verified"}` |

## `profile_snapshots` (internal, 3 rows)

```
id:INTEGER, source_id:TEXT, crawled_at:TEXT, ok:INTEGER, fields_json:TEXT, error_kind:TEXT, http_status:INTEGER, body_bytes:INTEGER, pages_read:INTEGER
```

## `project_bid_observations`

- `nafezly`: **17033 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `observation_id` | INTEGER | 100% (17033/17033) | 17033 | `17097`, `17096`, `17095` |
| `site_project_id` | INTEGER | 100% (17033/17033) | 87 | `59892`, `59919`, `59957` |
| `performer_key` | TEXT | 100% (17033/17033) | 1407 | `411008`, `440320`, `383597` |
| `display_name` | TEXT | 7% (1247/17033) | 688 | `Mohamed Ahmed`, `Mohamed Mahmoud`, `Mohamed Khaled` |
| `bid_amount` | REAL | 0% (0/17033) | 0 | — |
| `bid_amount_text` | TEXT | 0% (0/17033) | 0 | — |
| `delivered_days` | INTEGER | 0% (0/17033) | 0 | — |
| `state` | TEXT | 0% (0/17033) | 0 | — |
| `observed_at_utc` | TEXT | 100% (17033/17033) | 729 | `2026-12-11T18:06:33.4035139+00:00`, `2026-12-11T18:00:59.8579976+00:00`, `2026-12-12T12:54:23.5579678+00:00` |
| `payload_json` | TEXT | 100% (17033/17033) | 1 | `{"amount":null,"days":null,"state":null}` |

## `project_bidders`

- `nafezly`: **2568 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `site_project_id` | INTEGER | 100% (2568/2568) | 87 | `59892`, `59957`, `59988` |
| `performer_key` | TEXT | 100% (2568/2568) | 1401 | `411008`, `440320`, `222122` |
| `display_name` | TEXT | 100% (2568/2568) | 1227 | `Mohamed Ahmed`, `Ahmed Mohamed`, `Saher Amr` |
| `bid_amount` | REAL | 0% (0/2568) | 0 | — |
| `bid_text` | TEXT | 100% (2568/2568) | 2546 | `السلام عليكم ورحمة الله وبركاته اخي لقد قرات طلبگ ومستعد في…`, `السلام عليكم اقدر انفذلك طلبك فى الوقت المحدد وبكل احترافيه…`, `السلام عليكم أخي الكريم 🌹  يسعدني العمل معك وتنفيذ طلبك.  و…` |
| `delivered_days` | INTEGER | 0% (0/2568) | 0 | — |
| `state` | TEXT | 0% (0/2568) | 0 | — |
| `seen_at` | TEXT | 100% (2568/2568) | 87 | `2026-12-11T18:06:33.4035139+00:00`, `2026-12-11T18:00:59.8579976+00:00`, `2026-12-12T12:54:23.5579678+00:00` |

## `project_skills`

- `mostaql`: **5 rows**
- `nafezly`: **482 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `project_id` | INTEGER | — | — | 0 | — |
| `name` | TEXT | 100% (5/5) | 100% (482/482) | 113 | `دعم مكتب المساعدة`, `برمجة`, `الدعم الفني` |
| `url` | TEXT | 100% (5/5) | 0% (0/482) | 5 | `https://mostaql.com/projects/skill/workflow-automation`, `https://mostaql.com/projects/skill/phone-support`, `https://mostaql.com/projects/skill/helpdesk` |

## `project_snapshots`

- `mostaql`: **6216 rows**
- `nafezly`: **3663 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `snapshot_id` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 6216 | `69`, `70`, `71` |
| `site_project_id` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 235 | `1297317`, `1297619`, `1297594` |
| `project_id` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 235 | `1297317`, `1297619`, `1297594` |
| `observed_at_utc` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 1359 | `2026-12-05T13:44:21.8056013+00:00`, `2026-12-06T12:12:03.8969304+00:00`, `2026-12-07T10:34:34.0079863+00:00` |
| `status` | TEXT | 0% (1/6216) | 100% (3663/3663) | 4 | `مفتوح`, `تحت التنفيذ`, `مكتمل` |
| `proposal_count` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 154 | `0`, `1`, `2` |
| `budget_raw` | TEXT | 0% (1/6216) | 100% (3663/3663) | 7 | `$100.00`, `10 - 25 $`, `50 - 100 $` |
| `description_hash` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 239 | `9df28ffd40fe0c601a5c574f77c4739866ee95c54d905246fe6587c00c7…`, `6cef20e9f48559b4fb82e1f59034c69606d88693697ec6e163e2f3c6b5f…`, `5a08b3c8e46db6ded8d1ca38720b81595c582e80cd6ef360ebc036bdb21…` |
| `content_hash` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 6190 | `b9351db05a42b095e2faca43bc154db09cb4665f9fe1485d4fecb72a2df…`, `f182f963da8fb2d402e97528c40eebd6e2e517ec9a2c3a20fd79139e6c1…`, `ecd8f7d1a967bbc98083203a6b1339346fc854332b7783d584e2933c882…` |
| `enrichment_status` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 2 | `Pending`, `Enriched` |
| `auth_mode` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 1 | `anonymous` |
| `fencing_token` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 1359 | `d9eec2199a3a46f8a362c15cc9b68b4a`, `aefc13f61b9b4e648ce929f968a2d155`, `aa55d947bebd47898772013a386748be` |
| `title` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 234 | `تصميم واجهة`, `مساعد تنفيذي عن بُعد – تنظيم ومتابعة المهام لمدة 30 يومًا`, `مطلوب مصمم جرافيك للتعاون المستمر مع متجر إلكتروني (تصاميم …` |
| `url` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 236 | `https://mostaql.com/project/1297317-%D8%AA%D8%B5%D9%85%D9%8…`, `https://mostaql.com/project/1297619-%D9%85%D8%B3%D8%A7%D8%B…`, `https://mostaql.com/project/1297594-%D9%85%D8%B7%D9%84%D9%8…` |
| `client_name` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 208 | `عبدالله م.`, `Hesham A.`, `Ali S.` |
| `publish_time_number` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 59 | `1`, `2`, `3` |
| `publish_time_text` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 107 | `منذ ساعة`, `منذ ساعتين`, `منذ 3 ساعات` |
| `proposal_count_text` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 155 | `أضف أول عرض`, `عرض واحد`, `عرضان` |
| `description` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 239 | `تصميم واجهه بروفايل مطري العماره جاهزه عظم الان`, `أبحث عن مستقل لديه خبرة في الدعم الإداري والتنظيم والمتابعة…`, `السلام عليكم، أمتلك متجرا إلكترونيا على Shopify لمنتجات الع…` |
| `delivery_days` | INTEGER | 0% (0/6216) | 81% (2962/3663) | 12 | `1`, `7`, `2` |
| `owner_id` | INTEGER | 0% (1/6216) | 81% (2962/3663) | 82 | `85533169`, `238284568106872`, `218377243456184` |
| `enriched_at` | TEXT | 0% (1/6216) | 81% (2962/3663) | 662 | `2026-12-12T13:00:05.6835709+00:00`, `2026-12-07T11:22:06.6316690+00:00`, `2026-12-07T11:06:11.4624301+00:00` |
| `skill_count` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 10 | `0`, `5`, `7` |
| `asset_count` | INTEGER | 100% (6216/6216) | 100% (3663/3663) | 1 | `0` |
| `skills_text` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 88 | ``, `أتمتة سير العمل|الأتمتة|الدعم الفني|برمجة|دعم مكتب المساعدة`, `Analytics|Microsoft Excel|الإدارة|معالجة البيانات` |
| `assets_text` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 1 | `` |
| `client_meta` | TEXT | 0% (0/6216) | 0% (0/3663) | 0 | — |
| `project_type` | TEXT | 0% (1/6216) | 0% (0/3663) | 1 | `عقد متجدد` |
| `renewal_period` | TEXT | 0% (1/6216) | 0% (0/3663) | 1 | `شهر` |
| `executor_name` | TEXT | 0% (0/6216) | 0% (5/3663) | 5 | `Rolan Sameh`, `Huthyfa Moamen`, `Doha Eloraby` |
| `enrichment_error` | TEXT | 0% (0/6216) | 0% (8/3663) | 3 | `HTTP-003: Request to 'https://nafezly.com/project/60216' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60210' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60209' ti…` |
| `enrichment_error_at` | TEXT | 0% (0/6216) | 0% (8/3663) | 3 | `2026-12-11T18:11:00.7327805+00:00`, `2026-12-11T18:11:50.6464770+00:00`, `2026-12-11T18:11:39.1562081+00:00` |
| `budget_shape` | TEXT | 3% (166/6216) | 3% (98/3663) | 2 | `unset`, `exact`, `range` |
| `budget_currency_iso` | TEXT | 0% (1/6216) | 3% (98/3663) | 1 | `USD` |
| `budget_billing_unit` | TEXT | 3% (166/6216) | 3% (98/3663) | 2 | `unknown`, `recurring`, `fixed` |
| `budget_quality_status` | TEXT | 100% (6216/6216) | 100% (3663/3663) | 3 | `valid`, `absent`, `inferred_drift` |
| `drift_notes_json` | TEXT | 0% (1/6216) | 0% (0/3663) | 1 | `["Expected Range, observed Exact; recovered via Structural"]` |

## `projection_watermarks` (internal, 2 rows)

```
source_id:TEXT, last_sequence:INTEGER, source_sequence:INTEGER, source_watermark_utc:TEXT, updated_at_utc:TEXT
```

## `projects`

- `mostaql`: **235 rows**
- `nafezly`: **131 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `project_id` | INTEGER | 100% (235/235) | 100% (131/131) | 235 | `1244288`, `1252404`, `1254026` |
| `site_project_id` | INTEGER | 100% (235/235) | 100% (131/131) | 235 | `1244288`, `1252404`, `1254026` |
| `title` | TEXT | 100% (235/235) | 100% (131/131) | 234 | `جمع 1000 اقتباس و100 تقرير و100 دراسة موثقة بالمصادر والروا…`, `وضع وتنفيذ خطة تواصل مباشر لجلب عملاء B2B لشركة تسويق رقمي …`, `نموذج وثيقة تحليل + وثيقة بين المحلل والمبرمج` |
| `url` | TEXT | 100% (235/235) | 100% (131/131) | 235 | `https://mostaql.com/project/1298629-%D8%AA%D8%B5%D9%85%D9%8…`, `https://mostaql.com/project/1298622-%D8%AA%D8%B5%D9%85%D9%8…`, `https://mostaql.com/project/1298621-%D9%85%D8%B7%D9%84%D9%8…` |
| `client_name` | TEXT | 100% (235/235) | 100% (131/131) | 207 | `Mohammed A.`, `محمد ا.`, `عبدالله م.` |
| `client_meta` | TEXT | 0% (0/235) | 0% (0/131) | 0 | — |
| `publish_time_number` | INTEGER | 100% (235/235) | 100% (131/131) | 25 | `5`, `6`, `4` |
| `publish_time_text` | TEXT | 100% (235/235) | 100% (131/131) | 30 | `منذ 5 ساعات`, `منذ 6 ساعات`, `منذ 4 ساعات` |
| `proposal_count` | INTEGER | 100% (235/235) | 100% (131/131) | 70 | `10`, `6`, `5` |
| `proposal_count_text` | TEXT | 100% (235/235) | 100% (131/131) | 71 | `6 عروض`, `5 عروض`, `10 عروض` |
| `description` | TEXT | 100% (235/235) | 100% (131/131) | 235 | `وصف الوظيفة: مطلوب مستقل محترف ومتمكن من منصة GoHighLevel و…`, `وصف المشروع: نبحث عن مهندس أتمتة وذكاء اصطناعي محترف (AI Au…`, `وصف المشروع: أبحث عن مبرمج محترف لديه خبرة في الذكاء الاصطن…` |
| `budget` | TEXT | 0% (1/235) | 100% (131/131) | 7 | `$100.00`, `10 - 25 $`, `50 - 100 $` |
| `delivery_days` | INTEGER | 0% (0/235) | 72% (94/131) | 12 | `1`, `2`, `7` |
| `project_status` | TEXT | 0% (1/235) | 100% (131/131) | 4 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `executor_name` | TEXT | 0% (0/235) | 15% (20/131) | 20 | `مصطفى`, `حسن رضا`, `Timour Fayez` |
| `owner_id` | INTEGER | 0% (1/235) | 72% (94/131) | 82 | `85533169`, `270857359480845`, `253810124750724` |
| `is_unread` | INTEGER | 100% (235/235) | 100% (131/131) | 1 | `1` |
| `enrichment_status` | TEXT | 100% (235/235) | 100% (131/131) | 2 | `Pending`, `Enriched` |
| `discovered_at` | TEXT | 100% (235/235) | 100% (131/131) | 149 | `2026-12-07T10:34:34.0079863+00:00`, `2026-12-05T13:44:21.8056013+00:00`, `2026-12-06T12:12:03.8969304+00:00` |
| `enriched_at` | TEXT | 0% (1/235) | 72% (94/131) | 94 | `2026-12-12T13:00:05.6835709+00:00`, `2026-12-12T13:03:33.6683361+00:00`, `2026-12-12T13:00:20.0645735+00:00` |
| `project_type` | TEXT | 0% (1/235) | 0% (0/131) | 1 | `عقد متجدد` |
| `renewal_period` | TEXT | 0% (1/235) | 0% (0/131) | 1 | `شهر` |
| `enrichment_error` | TEXT | 1% (3/235) | 8% (11/131) | 11 | `HTTP-003: Request to 'https://mostaql.com/project/1297572' …`, `HTTP-003: Request to 'https://mostaql.com/project/1297569' …`, `HTTP-003: Request to 'https://mostaql.com/project/1297429' …` |
| `enrichment_error_at` | TEXT | 1% (3/235) | 8% (11/131) | 11 | `2026-12-12T12:56:03.4042339+00:00`, `2026-12-12T12:50:50.6023659+00:00`, `2026-12-12T12:49:50.6635968+00:00` |

## `schema_module_migrations` (internal, 17 rows)

```
module_id:TEXT, version:INTEGER, name:TEXT, checksum:TEXT, applied_at_utc:TEXT
```

## `sqlite_stat1` (internal, 29 rows)

```
tbl:, idx:, stat:
```

## `telemetry_events`

- `mostaql`: **80 rows**
- `nafezly`: **2121 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `id` | INTEGER | 100% (80/80) | 100% (2121/2121) | 2121 | `1`, `2`, `3` |
| `event_type` | TEXT | 100% (80/80) | 100% (2121/2121) | 1 | `enrichment_http` |
| `occurred_at` | TEXT | 100% (80/80) | 100% (2121/2121) | 2121 | `2026-12-12T13:03:15.2374739+00:00`, `2026-12-12T13:00:06.3194874+00:00`, `2026-12-12T12:57:59.2016812+00:00` |
| `severity` | TEXT | 100% (80/80) | 100% (2121/2121) | 3 | `info`, `warn`, `error` |
| `payload_json` | TEXT | 100% (80/80) | 100% (2121/2121) | 746 | `{"synthetic": true, "status": 200, "latency_ms": 315, "titl…`, `{"synthetic": true, "status": 200, "latency_ms": 225, "titl…`, `{"synthetic": true, "status": 200, "latency_ms": 405, "titl…` |

## `user_bids`


| column | type |  | distinct (max) | samples |
|---|---|---|---|
| `site_project_id` | INTEGER |  | 0 | — |
| `my_bid_amount` | REAL |  | 0 | — |
| `agreed_deal_price` | REAL |  | 0 | — |
| `outcome` | TEXT |  | 0 | — |
| `project_title` | TEXT |  | 0 | — |
| `category` | TEXT |  | 0 | — |
| `delivered_days` | INTEGER |  | 0 | — |
| `bid_created_at` | TEXT |  | 0 | — |
| `awarded_at` | TEXT |  | 0 | — |

## `user_profile` (internal, 1 rows)

```
source_id:TEXT, username:TEXT, target_band:TEXT, availability:TEXT, usual_speed_days:INTEGER, completeness_missing_json:TEXT, updated_at:TEXT
```

## `user_profile_tags` (internal, 6 rows)

```
source_id:TEXT, kind:TEXT, slug:TEXT, name:TEXT
```

## Possibly-missed fields (100% empty everywhere)

Columns with rows present but zero non-null values on every platform —
either dead schema or data the source exposes that we never scrape:

- `owners.profile_url`
- `owners.rating`
- `owners.completed_projects_count`
- `performers.avatar_url`
- `project_bid_observations.bid_amount`
- `project_bid_observations.bid_amount_text`
- `project_bid_observations.delivered_days`
- `project_bid_observations.state`
- `project_bidders.bid_amount`
- `project_bidders.delivered_days`
- `project_bidders.state`
- `project_skills.project_id`
- `project_snapshots.client_meta`
- `projects.client_meta`

## Known schema gaps (from docs/analysis O-4)

- `listed_at_utc` / `listed_at_precision` — exact publish timestamp
- `owners.registered_at_utc` — normalized owner registration date
- `proposal_lo` / `proposal_hi` / `proposal_shape` — range bounds
- `client_meta` extraction depth in Mostaql `DetailParser`
- `canonical_skill_id` / `skill_category` skill taxonomy
- `risk_projects` AASE abuse scoring snapshots
