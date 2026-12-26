---
name: Admin Timing
url: /admin/timing
access: protected
---

# Admin Timing

Temporal analytics dashboard displaying intraday and weekday posting heatmaps
alongside payday cycles.

## Inside

```text
Timing analytics page    # protected operator; spec: analysis/timing/
  filters     = <source, timezone baseline, date window>
  charts      = <intraday/weekday activity heatmap + monthly payday curve>
```
