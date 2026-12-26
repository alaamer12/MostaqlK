---
name: Delete Account
url: /account/delete
access: private
---

# Delete Account

Re-authenticated account deletion workflow removing learner profile, history,
and session (`noindex`).

## Inside

```text
Account deletion page    # noindex; secondary/account management
  warning     = <irreversible deletion disclosure>
  form        = <current password re-authentication + explicit confirmation>
```
