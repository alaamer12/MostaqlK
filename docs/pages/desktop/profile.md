# Desktop: User Profile (`profile`)

> Per-source freelancer profile acquisition, manual fallback editor, snapshot read-back cards, and canon completeness gauge (`اكتمال`).
> Mockup: [`../../../design/surfaces/desktop/pages/profile.html`](../../../design/surfaces/desktop/pages/profile.html).

- **Host & Layout:** `apps/maui/Features/Profile/Views/ProfilePage.xaml` -> `Layouts/ProfileWindowsLayout.xaml`
- **Channel Status:** `canary` (wired via `ISourcePageContribution` + `RailAvatar` + `CompletenessRing`, dev95–dev118).
- **Behavior:**
  - Stores per-source snapshots in `profile_snapshots` (`ok=1` append-only; failed crawls never overwrite good data, `R2.8`).
  - Renders stored profile + `ProfileCompletenessEngine` ratio (`filled / ProfileCanon.Count` — Mostaql 25 slots, Nafezly 9 slots, `D62`) immediately without blocking on network session probe (`C17`, 8s timeout).
  - Supports WAF-minted crawl (`ProfileReadMinIntervalMinutes`), manual entry (`usual_speed_days` numeric days `D59`, structured skills/interests `R2.1`), and state force-params (`?cookies=`, `?reread=`, `?read=none`, `?form=empty`).
