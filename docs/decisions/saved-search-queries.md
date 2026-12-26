# Saved-Search Queries — consumer-pasted listing filters as first-class alert channels

**Date:** 2026-12-24 · **Branch:** `feat/telegram` · **Scope:** `apps/admin`
Platform API + `apps/telegram` bot

## The question the work asked

How should a Telegram subscriber's pasted projects URL / raw query string
(`category=…&duration=15-30&sort=latest`) become a reliable alert channel,
given that
(a) the site's own filter grammar is the only thing that can honor arbitrary
params
(facet slugs, encoded Arabic skill lists, duration buckets) and (b) the bot's
alert
pipeline today only matches the global enriched feed against source/category
prefs?

## Context at the time

- `ISourceDiscovery.DiscoverAsync(QueryString)` already passes the query string
  verbatim into the site's listing URL (`BuildListingUrl`) — one call is both a
  validation ping and a poll.
- The enriched feed (`api_enriched_feed`) is immutable/append-only per project;
  a
  project can satisfy N saved queries simultaneously.
- mostaql's rate budget is `effective_rpm=2.0`; every fetch must pass through
  `SourceAccessPolicy.PrepareAsync` +
  `SourceRuntime.Rate.WaitForDiscoveryAsync`.
- The bot ledger PK `(chat_id, source_id, site_project_id)` already dedupes
  alerts.

## Real options considered

| Option                                                                                                                                                                                                               | Verdict                                                                                                                                                                                                                      |
| -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **A. Query-as-saved-search** (chosen): verbatim query → admin canonicalizes/dedups/validates → scheduler polls each distinct active query → hits attribution → per-query feed → bot alerts subscribers of that query | Only architecture that honors arbitrary site params "not our problem"-style; global dedup keeps distinct-query count small enough for 2 rpm                                                                                  |
| B. Query-as-post-filter: parse params into structured prefs evaluated by `ProjectMatchPolicy`                                                                                                                        | Rejected: facet slugs ≠ skill names (no mapping exists), `duration` is free text, encoded Arabic `skills=` lists are unparseable post-hoc. Every new site param would need new stored data — back to "our problem" per param |
| C. Piggyback query polls inside `DiscoverOnceAsync` under the source discovery lease                                                                                                                                 | Rejected: couples unrelated work to the main tick, lengthens lease hold (2 min) across N sequential fetches, and a query failure could stall primary discovery                                                               |
| D. Annotate feed rows with `matchedQueries`                                                                                                                                                                          | Rejected: feed rows are per-project and immutable; N queries per project cannot be represented without row duplication or a join table — which is exactly the hits table chosen instead                                      |

## Choices made

1. **Separate Hangfire job** `mostaqlk-admin-query-discovery` (cron
   `*/5 * * * *`,
   `Admin:QueryPollCron` overridable) → `SavedQueryPoller.PollDueAsync`.
   Per-query
   atomic claim is the `last_polled_at_utc` conditional UPDATE — the poll
   interval
   doubles as the lease, so overlapping ticks cannot double-fetch.
2. **Attribution table**
   `api_project_query_hits(query_id, source_id, site_project_id,
   first_seen_at_utc,
   last_seen_at_utc)` — written by the poller for every project the
   listing surfaced (not only new ones); self-healing because each poll
   rewrites it.
   `api_saved_queries.project_count` = `COUNT(hits)` (steady-state truth).
3. **Query alerts bypass source/category prefs** — the saved query IS the
   filter;
   `EnqueueQueryMatchesAsync` enqueues for active subscribers holding the
   query_id.
   Ledger PK dedupes against pref-matched alerts for the same project.
4. **Per-query feed** `GET /api/v1/queries/{queryId}/projects` joins hits →
   projects →
   `api_enriched_feed`, ordered by feed `seq`; pageToken digest bound to
   `savedquery:{queryId}` so cursors cannot cross endpoints or queries.
5. **Bot cursors** `query:{queryId}` in `telegram_feed_cursors`; query sync
   gated by
   the same `telegram.saved_queries` flag as registration (dark launch until
   enabled).
6. **Failure policy**: per-query `consecutive_failures++`, auto-`disabled` at
   5;
   rate-limit responses feed the shared `runtime.Rate` backoff exactly like
   `DiscoverOnceAsync`.
7. **Async validation (amended 2026-12-24 after live E2E)**: the registration
   ping
   initially ran synchronously inside `POST /queries` — live measurement showed
   it
   queueing ~120 s behind the source's serialized request gate under ingestion
   load,
   far past the bot's 30 s HTTP timeout (surfaced as `TG-004`/"service
   unavailable").
   Validation now runs in `SavedQueryValidationCoordinator` (in-memory,
   per-hash
   dedup): the endpoint answers `202 { status: "validating" }` immediately, the
   ping
   completes off-request through the same guarded path, and consumers re-POST
   with a
   FRESH `Idempotency-Key` per poll (the middleware caches 2xx per key — reuse
   would
   replay the stale 202). Refusals live in a 5-minute per-hash cache so a
   genuinely
   rejected query cannot hammer the site; infra failures are never cached, so
   they
   self-heal on the next poll. Chosen over Hangfire/a new `validating` schema
   status:
   validation is ephemeral user-facing work — a restart simply re-validates,
   and no
   migration or job plumbing was owed.

## Consequences

- Poll cost is bounded by global dedup (`subscriber_count > 0` + `active` only)
  and
  the shared rate budget; a disabled/zero-subscriber query is never fetched.
- Query-discovered projects flow through the existing `SaveDiscoveryBatchAsync`
  →
  enrichment → `api_enriched_feed` lanes unchanged — no parallel pipeline.
- Hit-attributed projects are expedited (`WorkPriority.Expedited` via
  `AdminIngestionStore.ExpeditePendingEnrichmentAsync`, pending/retryable items
  only): a saved query represents a subscriber actively waiting, so its
  projects
  must not sit behind the whole discovery backlog. This re-orders claims inside
  the lane — rate budgets, lane scheduling, and lease fencing are untouched.
- A query whose listing returns only already-known projects still refreshes
  hits
  cheaply; new projects alert on the next bot feed-sync cycle.

## Reversal boundary

All P2 state is additive (one table, one endpoint, one recurring job, one bot
sync
path behind `telegram.saved_queries`). Reverting = drop the job registration +
flag;
the hits table and feed endpoint can stay harmlessly or be removed by a later
migration. The bot's `telegram_subscriber_queries` rows simply stop being
synced.
