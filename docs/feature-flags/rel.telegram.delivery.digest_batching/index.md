---
key: rel.telegram.delivery.digest_batching
title: Telegram digest batching rollout
status: rolling-out
mode: soft-gate
type: release
scope: full
platforms: telegram
owner: telegram
created: 2026-12-26
last_state_change: 2026-12-26
review_by: 2027-06-01
base_ref: 06c6e4e
change_ref: b62b426
cleanup_ticket: TG-201
parent: ops.telegram.delivery.enabled
flag_source: TelegramFlags.RelTelegramDigestBatching (apps/telegram/FeatureFlags/TelegramFlags.cs)
safe_default: off
---

# Telegram digest batching rollout

> **Quick card.** State: `rolling-out` · Mode: `soft-gate` · Owner: telegram · Review by: 2027-06-01
> **Close:** flag OFF (default) — alerts send individually as today.
> **Reopen:** enable per-surface/channel targeting to roll digest batching
> out progressively; widen to 100% then retire via TG-201.

## What it is

Release flag gating batched digest delivery for Telegram alerts (grouping
multiple project events into one message per window). It can never exceed
its parent `ops.telegram.delivery.enabled` — an ops close on delivery wins
over any rollout state.

## Why it is flagged

Batching changes message volume and user-visible grouping; it rolls out
behind targeting rules so a regression is containable per cohort.

## Close / reopen

- **Close:** remove/disable the targeting rule (default `off` is already
  closed).
- **Reopen:** add targeting rules per cohort; promote to default-on only
  after soak, then remove the flag under TG-201.

## Surface inventory

| # | Kind | Location | Anchor | State when OFF | Close action | Reopen action |
|---|------|----------|--------|----------------|--------------|---------------|
| 1 | config | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `RelTelegramDigestBatching` | gated | catalog definition (done) | n/a |
| 2 | api | `apps/telegram/FeatureFlags/TelegramFlags.cs` | `IsDigestBatchingEnabled` | gated | facade read (done) | n/a |
| 3 | ui | `apps/telegram/Application/DeliveryWorkerService.cs` | `IsDeliveryEnabled` | gated | per-alert sends continue (consumer lands with TG-201) | n/a |
| 4 | test | `apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs` | `FlagRuleEngine` | gated | targeting/permille coverage | n/a |

## How to close

Ships `off` (safe default). Close = keep the flag off or remove/disable its
targeting rule; alerts keep sending individually — the pre-digest behavior.
Parent `ops.telegram.delivery.enabled` must be on for any send at all.

## How to reopen

1. Land the digest-collapse consumer behind
   `ITelegramFeatureFacade.IsDigestBatchingEnabled` (TG-201).
2. Insert a `ff_targeting_rules` row enabling the flag for the target
   surface/channel with an initial `rolloutPermille`.
3. Widen `rolloutPermille` to 10000 per channel; verify batched digests on
   the canary channel before full rollout.
4. Retire the flag via TG-201 once digest batching is permanent.

## Data and migrations

None planned. Digest batching changes *when* ledger rows flush, never their
schema; OFF keeps today's per-alert writes.

## Verification

- **Prove OFF:** flag off → `IsDigestBatchingEnabled` false → worker takes
  the per-alert path (no batching state consulted).
- **Prove ON (canary):** rule enabled for a test channel → batched digest
  payloads only on that channel.
- **Invariant tests:** `FeatureFlagsTests` targeting/permille suites.

## Drift log

- 2026-12-26 — Dossier created during `/ff` lite→scale migration; flag is
  defined ahead of its consumer (dormant release flag) so the rollout has
  a gate before the feature lands.
