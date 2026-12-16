# Desktop: Settings Shapes Catalog (`settings-shapes`)

> Isolated visual parity harness page rendering every `SettingsShape` enum variant through `SettingsRow`.
> Mockup: [`../../../design/surfaces/desktop/pages/settings-shapes.html`](../../../design/surfaces/desktop/pages/settings-shapes.html).

- **Host:** `apps/maui/Features/Settings/Views/SettingsShapesPage.xaml(.cs)`
- **Channel Status:** `canary` (dev parity test surface).
- **Launch Flags:** `--default-page=settings-shapes`, `--parity-shape=<shape>`, `--parity-state=<valid|clamped|error|disabled|partial>`.
- **Behavior:** Ensures 1:1 visual parity across all descriptor shapes (`Toggle`, `NumericBounded`, `TextEntry`, `EnumPicker`, `CookieEditor`, `ReadOnlyStat`, `ActionButton`, `LinkOut`, `InfoBanner`, `SectionHeader`, `Slider`, `MultiChoiceChips`, `SegmentedButtons`, `FilePicker`, `PlatformSwitches`).
