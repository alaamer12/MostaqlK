---
name: Edit Studio Release
url: /studio/releases/[id]
access: protected
---

# Edit Studio Release

Staff editor updating release notes, verification checksums, and active
download visibility (`noindex`).

## Inside

```text
Release editor           # protected staff; noindex
  guards      = <unknown release id -> 404>
  fields      = <version, notes, checksums, published toggle>
  actions     = <save changes or archive>
```
