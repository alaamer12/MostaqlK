---
name: Mobile More & Settings
url: mobile://more
access: public
---

Accordion-based mobile settings (`SettingsPanel.xaml` -> `Layouts/SettingsPanelMobileLayout.xaml`), platform enablement toggles, profile shortcut, and destructive data purge bottom sheet.

**Status:** `canary` · **Mockup:** [`../../../design/surfaces/mobile/pages/more.html`](../../../design/surfaces/mobile/pages/more.html) · [`../../../design/surfaces/mobile/pages/app.html`](../../../design/surfaces/mobile/pages/app.html)

## Inside

- Profile shortcut card linking to `profile`
- Grouped animated accordion cards (`<platform enablement toggles>`, `<custom active-highlight selectors>`, `<theme toggle>`)
- Destructive action row opening `<clear local archive confirmation bottom sheet>`
