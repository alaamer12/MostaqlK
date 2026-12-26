---
name: Admin Clients
url: /admin/clients
access: protected
---

# Admin Clients

Client behavior dashboard analyzing hiring cohorts, segment composition, and
supervised/escrow lift.

## Inside

```text
Clients analytics page   # protected operator; spec: analysis/clients/
  filters     = <source, date window, cohort selector>
  charts      = <hiring cohorts, segment shares, supervised lift>
```
