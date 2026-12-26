# Input: `platform-registry` (configuration entity)

Declarative capability and exclusive-signal registry governing all N registered
platforms.

**Basis:** `observed` in `mostaqlk_multi_platform_admin_v3_5.html` and `stated`
as the cross-platform architecture contract.

## Clean (canonical row per registered platform)

| field                                          | type                                                                    | note                                            |
| ---------------------------------------------- | ----------------------------------------------------------------------- | ----------------------------------------------- |
| `source_id`                                    | unique slug (`mostaql`, `nafezly`, `upwork`, ...)                       | immutable key                                   |
| `display_name`, `localized_name`, `short_code` | UTF-8 strings                                                           | UI labels & badges                              |
| `domain`                                       | hostname                                                                | reference only                                  |
| `default_currency`                             | ISO-4217                                                                | FX normalization anchor                         |
| `capabilities`                                 | map of `12` baseline capability keys -> boolean                         | drives `UNSUPPORTED` / `PARTIAL_COVERAGE` gates |
| `exclusive_capabilities`                       | list of `{key, label, route, rationale}`                                | unlocks platform-exclusive charts               |
| `limitations`                                  | map of unsupported capability key -> plain-language reason & mitigation | surfaced in warning banners & parity reports    |
| `baseline_coverage_pct`                        | derived `round(100 * count(capabilities == true) / 12)`                 | never edited by hand                            |
| `expected_budget_shape`                        | `range` \| `exact` \| `mixed`                                           | feeds `ISourceNormalizer` drift detection       |

## Baseline capabilities (`12` keys)

`marketPulse`, `awardOutcomes`, `bidVelocity`, `economics`, `skills`,
`clients`, `bidderProfiles`, `timing`, `contentBriefs`, `attachments`,
`sniperScoring`, `calibration`.

## Current registered coverage snapshot

- `mostaql`: `12/12` (`100%`) + exclusive `dormantAudit45d` (`lifecycle`)
- `nafezly`: `12/12` (`100%`) + exclusive `supervisedEscrow` (`clients`) —
  `attachments` flipped to public 2026-12-12 (project-card CDN chips,
  live-verified; only offer/bid attachments remain session-gated)
- `upwork`: `7/12` (`58%`, missing `awardOutcomes`, `bidVelocity`,
  `bidderProfiles`, `attachments`, `calibration`) + exclusive
  `connectsAndSpend` (`economics`)
