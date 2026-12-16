# Mobile: Search (`search`)

> Multi-layer mobile search screen (`البحث`) with FTS5 queries, right-opening RTL filter drawer, and sort/range bottom sheets.
> Visual mockup: [`search.html`](../../../design/surfaces/mobile/pages/search.html).

- **Route / Flag:** `--default-page=search` · **Status:** `canary`
- **Test Simulation States:** `--search-keyword-chosen`, `--search-manual-input`, `--search-sort-sheet`, `--search-drawer`, `--search-drawer-sheet`, `--search-no-results` (achieved up to `90.56%` SSIM in mobile visual parity benchmarks).
- **Behavior:** Android removes native `EditText`/`SearchBar` underlines (`RemoveNativeInputUnderlines`); Layer-1 drawer slides from RTL start (`+360dp`) hosting filter dimensions; Layer-2 bottom sheets handle multi-select/range options.
