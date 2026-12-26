---
name: Contact
url: /contact
access: public
---

# Contact

Public support and password-recovery inquiry form protected by CSRF, honeypot,
and IP rate limiting.

## Inside

```text
Contact page
  form        = <name, email, subject, message + CSRF & honeypot guards>
  feedback    = <submission confirmation or rate-limit / validation notice>
  recovery    = <support-assisted password recovery guidance>
```
