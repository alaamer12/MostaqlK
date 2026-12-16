---
name: Studio Sign In
url: /studio/signin
access: public
---

Dedicated staff authentication page isolated from learner accounts (`noindex`).

## Inside

    Staff login page         # noindex; separate staff PocketBase auth collection
      form        = <staff email + password + validation feedback>
