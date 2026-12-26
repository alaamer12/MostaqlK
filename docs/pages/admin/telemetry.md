---
name: Admin Telemetry
url: /admin/telemetry
access: protected
---

# Admin Telemetry

Operational telemetry dashboard displaying parser DOM drift rates, Hangfire job
runs, and source health controls.

## Inside

```text
Telemetry dashboard      # protected operator; spec: analysis/telemetry/
  health      = <per-source scraper health + circuit/session status>
  drift       = <T->T+1 field drift rate + unrecoverable fields>
  jobs        = <Hangfire recurring/enqueued job run log + triggers>
```
