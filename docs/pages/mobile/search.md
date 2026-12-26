---
name: Mobile Search
url: mobile://search
access: public
---

# Mobile Search

Multi-layer mobile search screen (`البحث`) powered by FTS5 queries,
right-opening RTL filter drawer, and sort/range bottom sheets.

**Status:** `canary` · **Mockup:**
[`../../../design/surfaces/mobile/pages/search.html`](../../../design/surfaces/mobile/pages/search.html)

## Inside

- Top search bar (`RemoveNativeInputUnderlines`) with `<keyword input>` and
  `<filter drawer trigger>`
- Results list with `<matching project cards>` or `<empty / no-results state>`
- Layer-1 RTL start filter drawer (`+360dp`) with `<filter dimensions>` and
  Layer-2 `<sort / range multi-select bottom sheets>`
