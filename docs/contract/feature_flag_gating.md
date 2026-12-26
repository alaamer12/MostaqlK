# Feature Flag Gating

- **Description:** Defines typed runtime toggle keys, evaluation precedence
  across runtime overrides, environment variables, and stored preferences, and
  non-destructive off-switch behavior. Excludes structural site-capability
  differences across external platforms.
- **Ownership:** OoU — Layer 1 (Pure Domain & Capabilities) owns flag key
  declarations, default values, and evaluation precedence over configuration
  snapshots supplied by Layer 2 and Layer 3.
- **Reason:** Ad-hoc boolean flags scattered in views or jobs corrupt schemas
  when disabled and diverge across hosts. Evaluating flags against one registry
  keeps Desktop, Mobile, and Admin consistent while protecting persisted data
  from ever being dropped on toggle.

## References

- Capability Parity Orchestration — models inherent platform support rather
  than temporary rollout switches.
- Authority Bus Mutations — propagates runtime override changes safely to
  active pipelines.
