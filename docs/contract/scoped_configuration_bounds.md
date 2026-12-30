# Scoped Configuration Bounds

- **Description:** Resolves every bounded runtime setting by intersecting six
  ordered constraint layers — System safety, Source tolerance, Surface host
  envelope, Channel × Environment, Plan entitlement, and User/operator
  request — into one effective value with exact clamping provenance. Excludes
  unbounded settings, UI layout, and transport-tier ladder rules (owned by the
  transport ADR).
- **Ownership:** AoU — Layer 1 owns `NumericBound`, `ConfigBoundConstraint`,
  `ConfigClampOutcome`, `EffectiveNumericResolution`, `ISurfaceConfigEnvelope`,
  `IConfigBoundsContributor`, and the pure `EffectiveConfigResolver` in
  `Foundation/Core/Configuration/`; Layer 1 also owns concrete surface
  envelopes and the plan-bounds contributor in `Capabilities/Core/ConfigBounds/`;
  Layer 2 owns `ISourceDescriptor` ceilings, settings storage, snapshot sources,
  and enforcement at pipeline startup and live reconfigure; Layer 3 renders
  provenance badges and upgrade CTAs.
- **Reason:** Scattered clamps (a hardcoded `28` in Admin, an unclamped
  desktop limiter, `int.MaxValue` source ceilings, `Min=1`-only catalog
  bounds) let one host hammer a remote site while another is frozen, and no
  surface can say *which* layer imposed a wall. One intersection engine with
  safety-first tie-breaking guarantees no host silently exceeds any layer,
  never sells an upgrade that cannot lift a cap, and fails closed on disjoint
  intervals. Price paid: bound declarations live in six places that must be
  kept consistent, enforced by `AccessVesselGate` and golden matrices.

## References

- Access Decision Vessel — the verdict layer that consumes plan bounds for
  `ClampedByPlan` remediation.
- Settings Catalog Authority — catalog descriptors declare shape/defaults;
  bounds resolution clamps the stored value, never rewrites the catalog.
- Transport Tiers Plugin Architecture — `AllowedTransportTiers` on surface
  envelopes intersects with `ISourceDescriptor.TransportRequirement`.
