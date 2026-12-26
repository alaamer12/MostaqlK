# Field Drift Telemetry Logging

- **Description:** Captures, queues, rotates, and expires per-field
  schema-drift diagnostic events asynchronously without dropping valid project
  records or polluting user interaction logs. Excludes field quality
  classification rules and operator dashboard analytics tables.
- **Ownership:** OoU — Layer 2 (Runtime & Site Sources) owns bounded
  non-blocking log streaming, daily file rotation caps, and directory retention
  pruning.
- **Reason:** High-volume drift diagnostics can overwhelm synchronous UI logs
  or disk storage during upstream site redesigns; isolating them inside a
  bounded drop-oldest writer keeps scraping non-blocking at the cost of
  discarding telemetry lines beyond daily queue caps.

## References

- Canonical Value Normalization — produces the single-field lineage verdicts
  evaluated for drift emission.
