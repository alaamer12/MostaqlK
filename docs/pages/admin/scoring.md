---
name: Admin Scoring
url: /admin/scoring
access: protected
---

Opportunity sniper queue presenting fill calibration, seriousness distribution, and candidate project inspection.

## Inside

    Scoring workbench        # protected operator; spec: analysis/scoring/
      filters     = <source, minimum score, status filters>
      charts      = <fill calibration + seriousness distribution>
      queue       = <ranked candidate opportunities + inspect dialog trigger>
