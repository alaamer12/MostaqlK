# Field Inventory — everything the pipeline persists

Generated: 2026-12-11T18:22:57+00:00 · DB: `apps/admin/.data/admin_live.db`
Regenerate: `python tools/parity/field_inventory.py`

Fill % = non-null rows / total rows **attributed to that platform** (direct `source_id`, or via `projects.project_id` join). Samples show the top raw values actually stored.

> E2E fixture rows (`example.invalid` URLs, `Fixture%` owners) are excluded from every count — they are test seeds, not scrape evidence.

## `admin_project_state` (internal, 442 rows)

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

- `mostaql`: **418 rows**
- `nafezly`: **225 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `id` | INTEGER | 100% (418/418) | 100% (225/225) | 418 | `45`, `46`, `47` |
| `site_project_id` | INTEGER | 100% (418/418) | 100% (225/225) | 209 | `1244288`, `1252404`, `1254026` |
| `kind` | TEXT | 100% (418/418) | 100% (225/225) | 2 | `lifecycle`, `enrichment` |
| `status` | TEXT | 100% (418/418) | 100% (225/225) | 5 | `retryable`, `pending`, `failed` |
| `lane` | INTEGER | 100% (418/418) | 100% (225/225) | 3 | `1`, `2`, `3` |
| `due_at_utc` | TEXT | 100% (418/418) | 100% (225/225) | 364 | `2026-12-11T17:59:22.2976865+00:00`, `2026-12-11T18:06:17.2963290+00:00`, `2026-12-11T18:03:08.3685266+00:00` |
| `interval_minutes` | REAL | 100% (418/418) | 100% (225/225) | 68 | `2.0`, `247.51772324395725`, `172.58030279081746` |
| `attempt_count` | INTEGER | 100% (418/418) | 100% (225/225) | 6 | `0`, `5`, `1` |
| `lease_token` | TEXT | 0% (0/418) | 1% (2/225) | 2 | `e425de33fab540f68af1400f1aff0756`, `3e07269eeed344d59ee3cfdc84b5d2d8` |
| `lease_until_utc` | TEXT | 0% (0/418) | 1% (2/225) | 2 | `2026-12-11T18:19:35.5496051+00:00`, `2026-12-11T18:19:28.0784612+00:00` |
| `last_error_code` | TEXT | 86% (360/418) | 50% (113/225) | 2 | `INGEST-SESSION-001`, `HTTP-003`, `HTTP-002` |
| `last_error_at_utc` | TEXT | 86% (360/418) | 50% (113/225) | 360 | `2026-12-11T18:17:35.5488315+00:00`, `2026-12-11T18:17:04.4288205+00:00`, `2026-12-11T18:16:59.5013092+00:00` |
| `created_at_utc` | TEXT | 100% (418/418) | 100% (225/225) | 196 | `2026-12-11T18:00:23.2224893+00:00`, `2026-12-11T17:59:22.2976865+00:00`, `2026-12-07T10:34:40.4600468+00:00` |
| `completed_at_utc` | TEXT | 0% (0/418) | 84% (188/225) | 188 | `2026-12-11T18:17:04.3497788+00:00`, `2026-12-11T18:15:15.7220601+00:00`, `2026-12-11T18:13:13.1205556+00:00` |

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


| column | type |  | distinct (max) | samples |
|---|---|---|---|
| `id` | INTEGER |  | 0 | — |
| `site_project_id` | INTEGER |  | 0 | — |
| `field_key` | TEXT |  | 0 | — |
| `expected_shape` | TEXT |  | 0 | — |
| `observed_shape` | TEXT |  | 0 | — |
| `extraction_path` | TEXT |  | 0 | — |
| `quality_status` | TEXT |  | 0 | — |
| `failure_code` | TEXT |  | 0 | — |
| `note` | TEXT |  | 0 | — |
| `raw_snippet` | TEXT |  | 0 | — |
| `observed_at_utc` | TEXT |  | 0 | — |

## `ingestion_outbox` (internal, 78660 rows)

```
sequence:INTEGER, event_id:TEXT, source_id:TEXT, event_type:TEXT, aggregate_key:TEXT, payload_json:TEXT, created_at:TEXT, processed_at:TEXT, attempts:INTEGER, last_error_code:TEXT
```

## `job_runs` (internal, 5552 rows)

```
logical_run_key:TEXT, kind:TEXT, source_id:TEXT, hangfire_job_id:TEXT, fence_token:TEXT, status:TEXT, created_at_utc:TEXT, started_at_utc:TEXT, finished_at_utc:TEXT, error_code:TEXT, items_processed:INTEGER
```

## `lifecycle_events`

- `nafezly`: **2267 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `event_id` | INTEGER | 100% (2267/2267) | 2267 | `1`, `2`, `3` |
| `site_project_id` | INTEGER | 100% (2267/2267) | 107 | `59938`, `59908`, `59900` |
| `project_id` | INTEGER | 100% (2267/2267) | 107 | `1000000059938`, `1000000059908`, `1000000059900` |
| `event_type` | TEXT | 100% (2267/2267) | 4 | `failed`, `rechecked`, `enriched` |
| `previous_status` | TEXT | 100% (2267/2267) | 5 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `new_status` | TEXT | 100% (2267/2267) | 5 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `previous_state` | TEXT | 100% (2267/2267) | 3 | `Active`, `مكتمل`, `PostCloseAudit` |
| `new_state` | TEXT | 100% (2267/2267) | 3 | `Active`, `PostCloseAudit`, `مكتمل` |
| `evidence_token` | TEXT | 100% (2267/2267) | 2149 | `discovery`, `fffca715dc604a1e989f71db5fc2fbe0`, `ffdeb6bbdd514cbb9d471cfb86f95a23` |
| `observed_at_utc` | TEXT | 100% (2267/2267) | 2267 | `2026-12-11T18:17:35.5434916+00:00`, `2026-12-11T18:16:59.4867695+00:00`, `2026-12-11T18:16:50.3747883+00:00` |
| `error_code` | TEXT | 61% (1376/2267) | 3 | `HTTP-003`, `HTTP-002`, `HTTP-001` |

## `owners`

- `nafezly`: **81 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `owner_id` | INTEGER | 100% (81/81) | 81 | `1000064546001`, `1000065085091`, `1000549930676` |
| `name` | TEXT | 100% (81/81) | 81 | `يونس جمال`, `منار منار`, `محمود المقدم` |
| `profile_url` | TEXT | 0% (0/81) | 0 | — |
| `avatar_url` | TEXT | 99% (80/81) | 66 | `/site_images/user.png`, `https://nafezly-production.fra1.cdn.digitaloceanspaces.com/…`, `https://nafezly-production.fra1.cdn.digitaloceanspaces.com/…` |
| `rating` | REAL | 0% (0/81) | 0 | — |
| `completed_projects_count` | INTEGER | 0% (0/81) | 0 | — |
| `hiring_rate_percent` | REAL | 0% (0/81) | 0 | — |
| `registered_at` | TEXT | 0% (0/81) | 0 | — |
| `open_projects_count` | INTEGER | 0% (0/81) | 0 | — |
| `in_progress_projects_count` | INTEGER | 0% (0/81) | 0 | — |
| `ongoing_communications_count` | INTEGER | 0% (0/81) | 0 | — |
| `last_seen_at` | TEXT | 100% (81/81) | 81 | `2026-12-11T18:17:04.3497788+00:00`, `2026-12-11T18:15:15.7220601+00:00`, `2026-12-11T18:13:13.1205556+00:00` |

## `performers`

- `mostaql`: **12 rows**
- `nafezly`: **1228 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `performer_key` | TEXT | 100% (12/12) | 100% (1228/1228) | 1228 | `performer-1`, `performer-10`, `performer-11` |
| `display_name` | TEXT | 100% (12/12) | 100% (1228/1228) | 1165 | `Synthetic Performer 9`, `Synthetic Performer 8`, `Synthetic Performer 7` |
| `profile_url` | TEXT | 100% (12/12) | 0% (0/1228) | 12 | `https://example.invalid/u/performer-9`, `https://example.invalid/u/performer-8`, `https://example.invalid/u/performer-7` |
| `avatar_url` | TEXT | 0% (0/12) | 0% (0/1228) | 0 | — |
| `rating` | REAL | 83% (10/12) | 0% (0/1228) | 7 | `5.0`, `4.8`, `4.7` |
| `completed_projects_count` | INTEGER | 100% (12/12) | 0% (0/1228) | 12 | `40`, `37`, `34` |
| `completion_rate` | REAL | 100% (12/12) | 0% (0/1228) | 5 | `0.86`, `0.82`, `0.94` |
| `live_presence` | TEXT | 100% (12/12) | 0% (0/1228) | 2 | `recent`, `online` |
| `last_seen_at` | TEXT | 100% (12/12) | 100% (1228/1228) | 82 | `2026-12-05T15:30:43.000000Z`, `2026-12-05T15:15:43.000000Z`, `2026-12-05T15:00:43.000000Z` |
| `fields_json` | TEXT | 100% (12/12) | 0% (0/1228) | 2 | `{"badge": "standard"}`, `{"badge": "verified"}` |

## `profile_snapshots` (internal, 3 rows)

```
id:INTEGER, source_id:TEXT, crawled_at:TEXT, ok:INTEGER, fields_json:TEXT, error_kind:TEXT, http_status:INTEGER, body_bytes:INTEGER, pages_read:INTEGER
```

## `project_bid_observations`

- `nafezly`: **16762 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `observation_id` | INTEGER | 100% (16762/16762) | 16762 | `16826`, `16825`, `16824` |
| `site_project_id` | INTEGER | 100% (16762/16762) | 84 | `59892`, `59919`, `59957` |
| `performer_key` | TEXT | 100% (16762/16762) | 1391 | `411008`, `440320`, `383597` |
| `display_name` | TEXT | 6% (976/16762) | 668 | `Mohamed Ahmed`, `Mohamed Mahmoud`, `Mohamed Khaled` |
| `bid_amount` | REAL | 0% (0/16762) | 0 | — |
| `bid_amount_text` | TEXT | 0% (0/16762) | 0 | — |
| `delivered_days` | INTEGER | 0% (0/16762) | 0 | — |
| `state` | TEXT | 0% (0/16762) | 0 | — |
| `observed_at_utc` | TEXT | 100% (16762/16762) | 721 | `2026-12-11T18:06:33.4035139+00:00`, `2026-12-11T18:00:59.8579976+00:00`, `2026-12-11T18:00:37.2707331+00:00` |
| `payload_json` | TEXT | 100% (16762/16762) | 1 | `{"amount":null,"days":null,"state":null}` |

## `project_bidders`

- `nafezly`: **2534 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `site_project_id` | INTEGER | 100% (2534/2534) | 84 | `59892`, `59957`, `59988` |
| `performer_key` | TEXT | 100% (2534/2534) | 1385 | `411008`, `440320`, `222122` |
| `display_name` | TEXT | 100% (2534/2534) | 1214 | `Mohamed Ahmed`, `Ahmed Mohamed`, `Saher Amr` |
| `bid_amount` | REAL | 0% (0/2534) | 0 | — |
| `bid_text` | TEXT | 100% (2534/2534) | 2513 | `السلام عليكم ورحمة الله وبركاته اخي لقد قرات طلبگ ومستعد في…`, `السلام عليكم اقدر انفذلك طلبك فى الوقت المحدد وبكل احترافيه…`, `السلام عليكم أخي الكريم 🌹  يسعدني العمل معك وتنفيذ طلبك.  و…` |
| `delivered_days` | INTEGER | 0% (0/2534) | 0 | — |
| `state` | TEXT | 0% (0/2534) | 0 | — |
| `seen_at` | TEXT | 100% (2534/2534) | 84 | `2026-12-11T18:06:33.4035139+00:00`, `2026-12-11T18:00:59.8579976+00:00`, `2026-12-11T18:00:37.2707331+00:00` |

## `project_skills`

- `nafezly`: **469 rows**

| column | type | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|
| `project_id` | INTEGER | — | 0 | — |
| `name` | TEXT | 100% (469/469) | 112 | `التصميم الإبداعي`, `إدخال البيانات`, `تصميم الجرافيك` |
| `url` | TEXT | 0% (0/469) | 0 | — |

## `project_snapshots`

- `mostaql`: **6166 rows**
- `nafezly`: **3633 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `snapshot_id` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 6166 | `69`, `70`, `71` |
| `site_project_id` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 209 | `1297317`, `1297619`, `1297594` |
| `project_id` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 209 | `1297317`, `1297619`, `1297594` |
| `observed_at_utc` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 1350 | `2026-12-05T13:44:21.8056013+00:00`, `2026-12-06T12:12:03.8969304+00:00`, `2026-12-07T10:34:34.0079863+00:00` |
| `status` | TEXT | 0% (0/6166) | 100% (3633/3633) | 4 | `مفتوح`, `تحت التنفيذ`, `مكتمل` |
| `proposal_count` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 154 | `0`, `1`, `2` |
| `budget_raw` | TEXT | 0% (0/6166) | 100% (3633/3633) | 7 | `10 - 25 $`, `50 - 100 $`, `100 - 250 $` |
| `description_hash` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 212 | `9df28ffd40fe0c601a5c574f77c4739866ee95c54d905246fe6587c00c7…`, `6cef20e9f48559b4fb82e1f59034c69606d88693697ec6e163e2f3c6b5f…`, `5a08b3c8e46db6ded8d1ca38720b81595c582e80cd6ef360ebc036bdb21…` |
| `content_hash` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 6140 | `b9351db05a42b095e2faca43bc154db09cb4665f9fe1485d4fecb72a2df…`, `f182f963da8fb2d402e97528c40eebd6e2e517ec9a2c3a20fd79139e6c1…`, `ecd8f7d1a967bbc98083203a6b1339346fc854332b7783d584e2933c882…` |
| `enrichment_status` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 2 | `Pending`, `Enriched` |
| `auth_mode` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 1 | `anonymous` |
| `fencing_token` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 1350 | `d9eec2199a3a46f8a362c15cc9b68b4a`, `aefc13f61b9b4e648ce929f968a2d155`, `aa55d947bebd47898772013a386748be` |
| `title` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 208 | `تصميم واجهة`, `مساعد تنفيذي عن بُعد – تنظيم ومتابعة المهام لمدة 30 يومًا`, `مطلوب مصمم جرافيك للتعاون المستمر مع متجر إلكتروني (تصاميم …` |
| `url` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 209 | `https://mostaql.com/project/1297317-%D8%AA%D8%B5%D9%85%D9%8…`, `https://mostaql.com/project/1297619-%D9%85%D8%B3%D8%A7%D8%B…`, `https://mostaql.com/project/1297594-%D9%85%D8%B7%D9%84%D9%8…` |
| `client_name` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 187 | `عبدالله م.`, `Hesham A.`, `Ali S.` |
| `publish_time_number` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 59 | `1`, `2`, `3` |
| `publish_time_text` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 107 | `منذ ساعة`, `منذ ساعتين`, `منذ 3 ساعات` |
| `proposal_count_text` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 155 | `أضف أول عرض`, `عرض واحد`, `عرضان` |
| `description` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 212 | `تصميم واجهه بروفايل مطري العماره جاهزه عظم الان`, `أبحث عن مستقل لديه خبرة في الدعم الإداري والتنظيم والمتابعة…`, `السلام عليكم، أمتلك متجرا إلكترونيا على Shopify لمنتجات الع…` |
| `delivery_days` | INTEGER | 0% (0/6166) | 81% (2958/3633) | 12 | `1`, `7`, `2` |
| `owner_id` | INTEGER | 0% (0/6166) | 81% (2958/3633) | 81 | `238284568106872`, `218377243456184`, `67253860683901` |
| `enriched_at` | TEXT | 0% (0/6166) | 81% (2958/3633) | 659 | `2026-12-07T11:22:06.6316690+00:00`, `2026-12-07T11:06:11.4624301+00:00`, `2026-12-05T20:38:18.4840306+00:00` |
| `skill_count` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 10 | `0`, `5`, `7` |
| `asset_count` | INTEGER | 100% (6166/6166) | 100% (3633/3633) | 1 | `0` |
| `skills_text` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 86 | ``, `Analytics|Microsoft Excel|الإدارة|معالجة البيانات`, `Bootstrap|CSS|HTML|تصميم الجرافيك|تصميم المواقع الإلكترونية…` |
| `assets_text` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 1 | `` |
| `client_meta` | TEXT | 0% (0/6166) | 0% (0/3633) | 0 | — |
| `project_type` | TEXT | 0% (0/6166) | 0% (0/3633) | 0 | — |
| `renewal_period` | TEXT | 0% (0/6166) | 0% (0/3633) | 0 | — |
| `executor_name` | TEXT | 0% (0/6166) | 0% (3/3633) | 3 | `Huthyfa Moamen`, `Doha Eloraby`, `Abdallah Eid` |
| `enrichment_error` | TEXT | 0% (0/6166) | 0% (6/3633) | 3 | `HTTP-003: Request to 'https://nafezly.com/project/60216' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60210' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60209' ti…` |
| `enrichment_error_at` | TEXT | 0% (0/6166) | 0% (6/3633) | 3 | `2026-12-11T18:11:00.7327805+00:00`, `2026-12-11T18:11:50.6464770+00:00`, `2026-12-11T18:11:39.1562081+00:00` |
| `budget_shape` | TEXT | 2% (116/6166) | 2% (68/3633) | 1 | `unset`, `range` |
| `budget_currency_iso` | TEXT | 0% (0/6166) | 2% (68/3633) | 1 | `USD` |
| `budget_billing_unit` | TEXT | 2% (116/6166) | 2% (68/3633) | 1 | `unknown`, `fixed` |
| `budget_quality_status` | TEXT | 100% (6166/6166) | 100% (3633/3633) | 2 | `valid`, `absent` |
| `drift_notes_json` | TEXT | 0% (0/6166) | 0% (0/3633) | 0 | — |

## `projection_watermarks` (internal, 2 rows)

```
source_id:TEXT, last_sequence:INTEGER, source_sequence:INTEGER, source_watermark_utc:TEXT, updated_at_utc:TEXT
```

## `projects`

- `mostaql`: **209 rows**
- `nafezly`: **113 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `project_id` | INTEGER | 100% (209/209) | 100% (113/113) | 209 | `1244288`, `1252404`, `1254026` |
| `site_project_id` | INTEGER | 100% (209/209) | 100% (113/113) | 209 | `1244288`, `1252404`, `1254026` |
| `title` | TEXT | 100% (209/209) | 100% (113/113) | 208 | `جمع 1000 اقتباس و100 تقرير و100 دراسة موثقة بالمصادر والروا…`, `نقل كتاب وإعادة تنسيقه في ملف وورد وبوربوينت بشكل إبداعي`, `مونوجرام عربي مخصص لتحويله الى تطريز` |
| `url` | TEXT | 100% (209/209) | 100% (113/113) | 209 | `https://mostaql.com/project/1298427-%D8%AA%D8%B7%D9%88%D9%8…`, `https://mostaql.com/project/1298426-%D9%85%D8%B7%D9%84%D9%8…`, `https://mostaql.com/project/1298425-%D9%85%D8%B7%D9%84%D9%8…` |
| `client_name` | TEXT | 100% (209/209) | 100% (113/113) | 187 | `Mohammed A.`, `محمد ا.`, `عبدالله م.` |
| `client_meta` | TEXT | 0% (0/209) | 0% (0/113) | 0 | — |
| `publish_time_number` | INTEGER | 100% (209/209) | 100% (113/113) | 25 | `5`, `6`, `4` |
| `publish_time_text` | TEXT | 100% (209/209) | 100% (113/113) | 30 | `منذ 5 ساعات`, `منذ 4 ساعات`, `منذ 6 ساعات` |
| `proposal_count` | INTEGER | 100% (209/209) | 100% (113/113) | 67 | `10`, `8`, `5` |
| `proposal_count_text` | TEXT | 100% (209/209) | 100% (113/113) | 67 | `8 عروض`, `5 عروض`, `4 عروض` |
| `description` | TEXT | 100% (209/209) | 100% (113/113) | 209 | `وصف الوظيفة: مطلوب مستقل محترف ومتمكن من منصة GoHighLevel و…`, `وصف المشروع: نبحث عن مهندس أتمتة وذكاء اصطناعي محترف (AI Au…`, `وصف المشروع: أبحث عن مبرمج محترف لديه خبرة في الذكاء الاصطن…` |
| `budget` | TEXT | 0% (0/209) | 100% (113/113) | 7 | `10 - 25 $`, `50 - 100 $`, `100 - 250 $` |
| `delivery_days` | INTEGER | 0% (0/209) | 81% (91/113) | 12 | `1`, `2`, `7` |
| `project_status` | TEXT | 0% (0/209) | 100% (113/113) | 4 | `مفتوح`, `مكتمل`, `تحت التنفيذ` |
| `executor_name` | TEXT | 0% (0/209) | 16% (18/113) | 18 | `مصطفى`, `حسن رضا`, `Timour Fayez` |
| `owner_id` | INTEGER | 0% (0/209) | 81% (91/113) | 81 | `270857359480845`, `253810124750724`, `246404620780283` |
| `is_unread` | INTEGER | 100% (209/209) | 100% (113/113) | 1 | `1` |
| `enrichment_status` | TEXT | 100% (209/209) | 100% (113/113) | 2 | `Pending`, `Enriched` |
| `discovered_at` | TEXT | 100% (209/209) | 100% (113/113) | 123 | `2026-12-07T10:34:34.0079863+00:00`, `2026-12-05T13:44:21.8056013+00:00`, `2026-12-06T12:12:03.8969304+00:00` |
| `enriched_at` | TEXT | 0% (0/209) | 81% (91/113) | 91 | `2026-12-11T18:17:04.3495303+00:00`, `2026-12-11T18:15:15.7218414+00:00`, `2026-12-11T18:13:13.1203250+00:00` |
| `project_type` | TEXT | 0% (0/209) | 0% (0/113) | 0 | — |
| `renewal_period` | TEXT | 0% (0/209) | 0% (0/113) | 0 | — |
| `enrichment_error` | TEXT | 0% (0/209) | 10% (11/113) | 11 | `HTTP-003: Request to 'https://nafezly.com/project/60216' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60210' ti…`, `HTTP-003: Request to 'https://nafezly.com/project/60209' ti…` |
| `enrichment_error_at` | TEXT | 0% (0/209) | 10% (11/113) | 11 | `2026-12-11T18:17:35.5452360+00:00`, `2026-12-11T18:16:59.4924112+00:00`, `2026-12-11T18:15:46.2247108+00:00` |

## `schema_module_migrations` (internal, 17 rows)

```
module_id:TEXT, version:INTEGER, name:TEXT, checksum:TEXT, applied_at_utc:TEXT
```

## `sqlite_stat1` (internal, 29 rows)

```
tbl:, idx:, stat:
```

## `telemetry_events`

- `mostaql`: **72 rows**
- `nafezly`: **2113 rows**

| column | type | mostaql fill% | nafezly fill% | distinct (max) | samples |
|---|---|---|---|---|---|
| `id` | INTEGER | 100% (72/72) | 100% (2113/2113) | 2113 | `1`, `2`, `3` |
| `event_type` | TEXT | 100% (72/72) | 100% (2113/2113) | 1 | `enrichment_http` |
| `occurred_at` | TEXT | 100% (72/72) | 100% (2113/2113) | 2113 | `2026-12-05T15:34:43.000000Z`, `2026-12-05T14:50:16.000000Z`, `2026-12-05T14:41:43.000000Z` |
| `severity` | TEXT | 100% (72/72) | 100% (2113/2113) | 3 | `info`, `warn`, `error` |
| `payload_json` | TEXT | 100% (72/72) | 100% (2113/2113) | 739 | `{"synthetic": true, "status": 200, "latency_ms": 315, "titl…`, `{"synthetic": true, "status": 200, "latency_ms": 225, "titl…`, `{"synthetic": true, "status": 200, "latency_ms": 405, "titl…` |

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
- `owners.hiring_rate_percent`
- `owners.registered_at`
- `owners.open_projects_count`
- `owners.in_progress_projects_count`
- `owners.ongoing_communications_count`
- `performers.avatar_url`
- `project_bid_observations.bid_amount`
- `project_bid_observations.bid_amount_text`
- `project_bid_observations.delivered_days`
- `project_bid_observations.state`
- `project_bidders.bid_amount`
- `project_bidders.delivered_days`
- `project_bidders.state`
- `project_skills.project_id`
- `project_skills.url`
- `project_snapshots.client_meta`
- `project_snapshots.project_type`
- `project_snapshots.renewal_period`
- `project_snapshots.drift_notes_json`
- `projects.client_meta`
- `projects.project_type`
- `projects.renewal_period`

## Known schema gaps (from docs/analysis O-4)

- `listed_at_utc` / `listed_at_precision` — exact publish timestamp
- `owners.registered_at_utc` — normalized owner registration date
- `proposal_lo` / `proposal_hi` / `proposal_shape` — range bounds
- `client_meta` extraction depth in Mostaql `DetailParser`
- `canonical_skill_id` / `skill_category` skill taxonomy
- `risk_projects` AASE abuse scoring snapshots
