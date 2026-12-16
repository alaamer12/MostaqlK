---
name: Learner Sign In
url: /signin
access: public
---

Cookie-backed learner authentication form (`noindex`).

## Inside

    Auth form page           # noindex; redirects authenticated learners
      form        = <email/username + password + validation feedback>
      links       = <signup link + forgot-password recovery link>
