# Parity audit tooling

Measures what each source platform (Mostaql, Nafezly, future sources) actually
delivers into the live store, on two axes:

- **Axis 1 — Keys & witnesses:** per-capability coverage (non-null rates and
  positive structural witness counts) for the 12 baseline capabilities plus
  declared exclusive capabilities.
- **Axis 2 — Values & taxonomies:** distinct raw status/enum strings mapped to
  canonical values; lossy many-to-one mappings and proxy metrics are flagged.

Null-vs-zero rule: a capability the platform does not expose is recorded as
`Unsupported` with NULL semantics — never as a zero count.

## Usage

```bash
python tools/parity/parity_audit.py [--db PATH] [--min-sample 100]
```

Defaults: `--db apps/admin/.data/admin_live.db`, outputs to `docs/parity/`,
raw per-project evidence CSVs to `apps/admin/.data/parity-audit/` (gitignored).

## Outputs

| File                                  | Tracked | Content                                                                        |
| ------------------------------------- | ------- | ------------------------------------------------------------------------------ |
| `docs/parity/parity-baseline.json`    | yes     | machine-readable baseline consumed by `ParityGateEvaluator` (schema_version 1) |
| `docs/parity/parity-audit-report.md`  | yes     | human-readable capability matrix, taxonomies, caveats                          |
| `apps/admin/.data/parity-audit/*.csv` | no      | row-level witness evidence per platform                                        |

The script is re-runnable: point `--db` at any snapshot of `admin_live.db` to
produce a temporal comparison input for the parity gate.
