# Planned Roadmap & Future Scope

> Explicitly deferred (`planned`) capabilities preserved from early roadmap
> planning. None of these block current `main` or `canary` releases.
> Active v4 personalization & competitor analysis lives separately in
> [`personalization-and-competitor-analysis.md`](personalization-and-competitor-analysis.md).

## 1. Implicit Behavioral Personalization & ML Upgrade (`planned`)

- **Behavioral Signals:** Track `opened`, `time_spent`
  (`clamp(log2(s+1)/log2(60), 0.5, 2.0)`), and `scrolled_past` (`-0.1` after >=
  3s visibility) with exponential decay (`λ = 0.05`, 90-day retention).
- **Six-Feature Scoring:** Skill affinity (`40%`), budget proximity (`20%`),
  category affinity (`20%`), freshness (`10%`), proposal preference (`5%`),
  delivery days (`5%`), plus ML.NET binary classifier upgrade path behind
  `IRecommendationEngine` once behavioral history exceeds warm-up threshold.

## 2. Advanced Structured Query Builder & Fuzzy Search (`planned`)

- Chip-based UI filter builder (`{field, operator, value}` ANDed) compiled via
  `QueryCompiler` field/operator whitelists alongside SQLite FTS5
  Arabic/English fuzzy re-ranking (`apps/desktop` + `apps/mobile` already have
  FTS5 + `TextNormalization`; structured chip builder UI on Desktop remains
  planned).

## 3. Mobile Companion, LAN Peer Sync & OS Push (`planned`)

- **Dormant Device Identity (`secp256k1` in `SecureStorage`):** Generates local
  keypair without accounts or recovery UI; activates to sign peer manifests
  when sync ships.
- **LAN Two-Way Union Sync:** Desktop QR code pairs Mobile on the same Wi-Fi
  network; `DiffEngine.ResolveAsync` computes `desktop_missing` /
  `mobile_missing` over immutable rows so both archives converge to their
  union.
- **Direct OS Push (FCM / APNs):** Desktop calls FCM/APNs directly using paired
  device tokens (`collapse_key` / `apns-collapse-id`) when the mobile app is
  closed, gated by `push_notifications_enabled`.
