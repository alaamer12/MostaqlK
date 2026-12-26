---
name: Academy Lessons Catalog
url: /lessons
access: public
---

# Academy Lessons Catalog

Searchable, filterable, sortable SSR catalog of published academy lessons
(`?filter` queries emit `noindex`).

## Inside

```text
Catalog page             # SSR; noindex when filter/query active
  controls    = <search input, category/level filters, sort order>
  grid        = <paginated published lesson cards>
  empty       = <no-match message + reset filters action>
```
