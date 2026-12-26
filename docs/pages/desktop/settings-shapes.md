---
name: Desktop Settings Shapes Catalog
url: desktop://settings-shapes
access: public
---

# Desktop Settings Shapes Catalog

Isolated visual parity harness (`SettingsShapesPage.xaml`) rendering every
`SettingsShape` enum variant through `SettingsRow` via
`--default-page=settings-shapes`.

**Status:** `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/settings-shapes.html`](../../../design/surfaces/desktop/pages/settings-shapes.html)

## Inside

- Parity flag selector (`--parity-shape=<shape>`,
  `--parity-state=<valid|clamped|error|disabled|partial>`)
- Rendered `SettingsRow` catalog (`Toggle`, `NumericBounded`, `TextEntry`,
  `EnumPicker`, `CookieEditor`, `ReadOnlyStat`, `ActionButton`, `LinkOut`,
  `InfoBanner`, `SectionHeader`, `Slider`, `MultiChoiceChips`,
  `SegmentedButtons`, `FilePicker`, `PlatformSwitches`)
