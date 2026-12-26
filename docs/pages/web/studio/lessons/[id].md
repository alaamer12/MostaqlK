---
name: Edit Studio Lesson
url: /studio/lessons/[id]
access: protected
---

# Edit Studio Lesson

Staff lesson editor updating an existing academy lesson by ID, including
chapters, media, and publish state (`noindex`).

## Inside

```text
Lesson editor            # protected staff; noindex
  guards      = <unknown lesson id -> 404>
  fields      = <metadata, Markdown chapters, media attachments, publish
  toggle>
  actions     = <save changes, preview, unpublish/delete>
```
