---
name: Admin Overview
url: /admin/overview
access: protected
---

# Admin Overview

Operator landing dashboard summarizing market pulse KPIs, ingestion volume,
platform shares, and pipeline health.

## Inside

```text
Admin overview page      # protected operator role; DuckDB + SQLite read
models
  filters     = <source platform selector + date range window>
  kpis        = <market volume, enrichment rate, platform shares>
  links       = <drill-down cards into lifecycle, economics, telemetry>
```
