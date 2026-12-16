---
name: Admin Timing
url: /admin/timing
access: protected
---

Temporal analytics dashboard displaying intraday and weekday posting heatmaps alongside payday cycles.

## Inside

    Timing analytics page    # protected operator; spec: analysis/timing/
      filters     = <source, timezone baseline, date window>
      charts      = <intraday/weekday activity heatmap + monthly payday curve>
