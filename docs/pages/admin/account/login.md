---
name: Admin Login
url: /admin/account/login
access: public
---

# Admin Login

Operator sign-in page backed by ASP.NET Identity cookie authentication,
IP/account throttling, and audit logging.

## Inside

```text
Admin login page         # noindex; redirects authenticated operators to
/admin/overview
  form        = <email + password + anti-forgery token>
  guards      = <lockout / IP rate-throttle warning>
```
