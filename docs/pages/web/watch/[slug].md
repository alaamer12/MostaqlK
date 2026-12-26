---
name: Watch Lesson
url: /watch/[slug]
access: public
---

# Watch Lesson

Published academy lesson viewer rendering sanitized Markdown, interactive
chapters, media, and learner progress/bookmarks.

## Inside

```text
Lesson watch page        # SSR HTML, indexable for published slugs
  guards      = <unpublished or missing slug -> 404>
  player      = <lesson media + chapter navigation>
  body        = <sanitized Markdown prose + takeaways>
  learner     = <bookmark & completion toggle when signed in>
  related     = <related lessons list>
```
