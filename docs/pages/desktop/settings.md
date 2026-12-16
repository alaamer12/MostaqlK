# Desktop: Settings (`settings`) & Shapes (`settings-shapes`)

> Descriptor-driven continuous settings surface (`النظام` + `المنصة` + source contributions + `الإجراءات`) and parity shape test bench.
> Mockups: [`settings.html`](../../../design/surfaces/desktop/pages/settings.html) · [`settings-shapes.html`](../../../design/surfaces/desktop/pages/settings-shapes.html).

- **Host & Layouts:** `apps/maui/Features/Settings/Views/SettingsPanel.xaml` -> `Layouts/SettingsPanelWindowsLayout.xaml`; `SettingsShapesPage.xaml`.
- **Channel Status:** `shipped (main)` / `canary` (adds `mostaql_waf_bootstrap_enabled`, `D41` rail placement, and `NafezlySettingsContribution`).
- **Behavior:**
  - Header features an inline `IconOnly` source tile switcher to inspect per-platform rows.
  - Band order governed by `SettingsCatalog.Compose` (`System` rank 0, `Platform` rank 10, module contributions rank 12+, `Actions` rank 90).
  - `PlatformEnablement` locks the last active platform switch with an explanation hint.
  - Cookie row binds `ICookieStoreProvider.For(activeSource)` and `MostaqlWafTokenProvider` kill switch where supported.
  - `SettingsShapesPage` (`--default-page=settings-shapes --parity-shape=<name>`) isolates individual `SettingsShape` controls for automated parity verification.
