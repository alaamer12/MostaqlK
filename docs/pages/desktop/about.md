# Desktop: About (`about`)

> App identity, version, channel diagnostics, and data-folder reveal screen.
> See [`onboarding.md`](onboarding.md) for the supporting-screens summary and [`../../../design/surfaces/desktop/pages/about.html`](../../../design/surfaces/desktop/pages/about.html) for the visual reference.

- **Host & Layout:** `apps/maui/Features/Projects/Views/AboutPage.xaml` -> `Layouts/AboutPageWindowsLayout.xaml`
- **Channel Status:** `shipped (main)` / `canary`
- **Behavior:** Shows `ApplicationDisplayVersion`, channel tag (`Stable` vs `Canary`), current schema DB path (`mostaqlk.sv{N}.db`), and opens the log directory via `IFileRevealService`.
