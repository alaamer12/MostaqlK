# Capability Parity Orchestration

- **Description:** Models source support across hierarchical feature,
  sub-feature, and schema-column tiers and evaluates full, partial, or
  unavailable parity dynamically. Excludes reversible operational rollout
  toggles and operator analytics UI layout.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns the capability
  catalog, coverage evaluation rules, and strict parity validation over source
  manifests declared in Layer 2.
- **Reason:** Centralizing parity logic prevents shared UIs and Admin exports
  from hardcoding platform branches or hiding unsupported data behind deceptive
  zeros. Price paid: sources must explicitly document reasons for every
  unsupported capability and wire extractors before claiming support.

## References

- Source Module Isolation — keeps platform-specific capability declarations
  sealed inside each source assembly.
- Feature Flag Gating — controls runtime operational switches independently of
  structural site support.
