---
name: Desktop User Profile
url: desktop://profile?sourceId=[source]
access: public
---

# Desktop User Profile

Per-source freelancer profile acquisition (`ProfilePage.xaml` ->
`Layouts/ProfileWindowsLayout.xaml`), manual fallback editor, append-only
snapshot read-back (`profile_snapshots`), and canon completeness gauge
(`اكتمال`).

**Status:** `canary` · **Mockup:**
[`../../../design/surfaces/desktop/pages/profile.html`](../../../design/surfaces/desktop/pages/profile.html)

## Inside

- Source switcher and `<completeness ring gauge>` (`ProfileCompletenessEngine`,
  Mostaql 25 slots / Nafezly 9 slots)
- Live crawl controls (`<WAF-minted fetch / re-read button>` respecting
  `ProfileReadMinIntervalMinutes`)
- Snapshot read-back cards (`<stored profile fields>`, non-blocking on 8s
  session probe)
- Manual fallback form (`<usual_speed_days numeric input>`,
  `<structured skills / interests chips>`, `<bio / rate fields>`)
