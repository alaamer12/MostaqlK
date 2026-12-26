---
name: Desktop Settings
url: desktop://settings
access: public
---

# Desktop Settings

Descriptor-driven continuous settings surface (`SettingsPanel.xaml` ->
`Layouts/SettingsPanelWindowsLayout.xaml`) ordered by `SettingsCatalog.Compose`.

**Status:** `shipped (main)` / `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/settings.html`](../../../design/surfaces/desktop/pages/settings.html)

## Inside

- Header with `<inline IconOnly source tile switcher>`
- `System` (`rank 0`) and `Platform` (`rank 10`) preference rows
- Per-source module contribution bands (`rank 12+`) including `<cookie editor>`
  (`ICookieStoreProvider`), `<WAF bootstrap toggle>`, and
  `<PlatformEnablement lock guard>` on last active source
- `Actions` band (`rank 90`) with `<save / reset / open data folder actions>`
