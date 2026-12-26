# ADR-0005 — Safe DWRR Scheduling and Rate Policy

| Field          | Value                                                               |
| -------------- | ------------------------------------------------------------------- |
| Status         | Accepted                                                            |
| Date           | 2026-11-27                                                          |
| Deciders       | Implementation agent under the no-question continuation instruction |
| Technical area | Ingestion, concurrency, source safety                               |
| Supersedes     | —                                                                   |
| Superseded by  | —                                                                   |

## Decision

Implement an Admin-only, per-source DWRR scheduler with a hard ceiling of 28
requests per minute, at most four enrichment workers, 1.5-second minimum
request spacing, and plus/minus 10 percent jitter. Start Mostaql at its
verified 2 RPM default rather than the mockup's 11.8 RPM. Reserve one P1
discovery request per 60 seconds and allocate remaining eligible requests
across lanes with a 6:3:2 quantum ratio.

Use SQLite leases with fencing tokens. On 429/403, halve the current rate with
a floor no higher than the configured base rate, freeze Lane 3 for 10 minutes,
and recover by 10 percent every five clean minutes up to the base. Apply
due-backlog pressure multipliers of 1.00, 1.35, and 1.75 at the documented
thresholds, always clamped by the source ceiling.

## Context

The supplied scheduler specifies 28 RPM/four workers, while other documents
mention higher rates and the mockup displays 11.8 RPM. The current canary
Mostaql default is 2 RPM. A header-less anonymous probe returned HTTP 403, but
a 2026-11-27 request using the production descriptor's exact User-Agent,
Accept, and Accept-Language headers returned HTTP 200 with 174,655 bytes. That
proves anonymous listing reachability only; it does not justify raising the
live default or prove authenticated ingestion.

The Admin also needs anti-starvation lifecycle work, which the desktop's
per-source token bucket and three-worker pool do not provide. The desktop
pipeline remains unchanged.

## Options considered

- **Adopt 30–100 RPM and 8–15 workers.** This contradicts the supplied safety
  ceiling and has no supporting traffic evidence. It was rejected.
- **Keep the desktop token bucket only.** This is safe but cannot express P1
  reserve, lifecycle lanes, relative lateness, or backlog pressure. It was
  rejected for Admin.
- **Use bounded per-source DWRR with conservative defaults and adaptive
  backoff.** This satisfies the scheduler design while keeping the initial live
  rate evidence-based. This is the chosen option.

## Rationale

The safe ceiling is a limit, not a target. DWRR prevents lifecycle work from
starving behind discovery while the per-source limiter prevents one source from
spending another source's budget. Fenced leases prevent duplicate work after
crashes or delayed workers.

## Consequences

- Scheduler configuration is validated as a whole: workers 1–4, spacing at
  least 1500 ms, RPM 1–28, P1 reserve no greater than the source budget.
- A scheduled item carries lane, due time, priority, interval, lease expiry,
  and fencing token. Workers commit results only when their fencing token still
  matches.
- Overdue work uses skip-to-now recovery instead of replaying every missed
  interval.
- The Admin cannot raise Mostaql above 2 RPM merely by saving the mockup
  defaults. Raising it is an explicit operator action and remains bounded by
  source capability and the global ceiling.
- HTTP clients use one pooled `SocketsHttpHandler`, streaming responses,
  bounded HTML, and cancellation. No scheduler path buffers an unbounded
  response or result set.
- Telemetry exposes effective RPM, spacing, lane distribution, backlog age,
  429/403 state, and recovery state.

## Reversal boundary

Rate defaults and lane quanta are configuration and policy values. Changing
them requires scheduler tests and operational evidence; it does not require
changes to source parsers or desktop pipeline code.
