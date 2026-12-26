# Channel Identity Isolation

- **Description:** Derives all channel-isolated persistent identifiers — data
  root directories, single-instance mutexes, OS notification identifiers, and
  startup registry keys — from one build-compiled channel flag. Excludes
  per-version log folder retention inside an already-selected channel root.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) defines the channel
  identity mapping consumed uniformly by Layer 2 services and Layer 3 OS
  integration hosts.
- **Reason:** Scattering channel suffixes across hosts causes canary builds to
  lock out or overwrite stable installations. Centralizing all derivations
  guarantees zero collision when both channels run simultaneously, at the cost
  of requiring hosts to pin the compiled channel once at process startup.
