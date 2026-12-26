# Access Decision Vessel & Scoped Configuration Bounds

- **Description:** Routes every gated feature access through one ordered,
  deterministic vessel of independent authority "souls" — ops release flags,
  security policy, host capability, source capability, commercial
  entitlement, and usage quota — returning a typed verdict with remediation
  intent and a complete audit trail. Excludes rollout-flag storage, capability
  manifest declarations, and billing-provider integration.
- **Ownership:** AoU — Layer 1 (Pure Domain & Capabilities) owns the neutral
  vessel types, soul contract, and verdict algebra in
  `Foundation/Core/Access/`; Layer 1 also owns the six concrete souls in
  `Capabilities/Core/Access/`; Layer 2 (Runtime & Site Sources) owns snapshot
  sources, caches, and pipeline enforcement; Layer 3 (App Hosts) owns
  presentation (`AccessGateView`, Telegram renderer, admin editors) and never
  re-implements precedence.
- **Reason:** Bare-boolean flag checks collapse five independent authorities
  into one bit, so a paywall can mask an ops kill-switch and a structural
  source gap can masquerade as a billing problem. One ordered vessel keeps
  denials honest (higher-precedence operational/security/structural denials
  always short-circuit commercial paywalls), keeps each authority's owner and
  lifecycle separate, and makes every decision auditable. Price paid: every
  gated surface consumes a verdict union instead of a bool, and souls must be
  registered once at each composition root.

## References

- Feature Flag Gating — the Tier-10 `FeatureFlagSoul` evaluates through the
  `/ff` precedence chain; flags never store plans, quotas, or RBAC.
- Capability Parity Orchestration — the Tier-40 `SourceCapabilitySoul`
  evaluates `/fc` manifests; `Partial` continues as `PassWithCaveat`.
- Scoped Configuration Bounds — the numeric companion engine that resolves
  clamped configuration with layer provenance.
- Authority Bus Mutations — `AccessSnapshotUpdated` and
  `SubjectSubscriptionChanged` propagate live snapshot changes.
