---
name: Create Studio Release
url: /studio/releases/new
access: protected
---

# Create Studio Release

Staff release creation form registering verified Windows desktop EXE/ZIP
artifacts and SHA-256 checksums (`noindex`).

## Inside

```text
Release publisher        # protected staff; noindex
  fields      = <version, channel, release notes, EXE/ZIP URLs, SHA-256
  hashes>
  actions     = <save or publish release>
```
