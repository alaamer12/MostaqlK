# Mobile: More & Settings (`more` / `settings`)

> Accordion-based mobile settings, platform enablement toggles, profile shortcut, and destructive data purge bottom sheet.
> Visual mockup: [`more.html`](../../../design/surfaces/mobile/pages/more.html) · [`app.html`](../../../design/surfaces/mobile/pages/app.html).

- **Host & Layout:** `SettingsPanel.xaml` -> `Layouts/SettingsPanelMobileLayout.xaml`
- **Route / Flag:** `--default-page=more` (`--more-opened`, `--more-closed`, `--more-bottomsheet-visible`) · **Status:** `canary`
- **Behavior:** Grouped animated accordion cards, custom active-highlight selectors replacing native pickers, theme toggle (`ThemeManager`), and confirmation bottom sheet for clearing local archive data.
