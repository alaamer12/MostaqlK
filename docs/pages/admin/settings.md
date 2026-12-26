---
name: Admin Settings
url: /admin/settings
access: protected
---

# Admin Settings

Operator configuration console controlling runtime rate/worker budgets,
CookieVault, Parquet exports, and DuckDB rebuilds.

## Inside

```text
Admin settings page      # protected operator; spec: analysis/settings/
  workers     = <per-source rate limit, concurrency, cadence controls>
  vault       = <CookieVault per-source session upload / clear>
  storage     = <Parquet export controls + DuckDB projection rebuild
  trigger>
```
