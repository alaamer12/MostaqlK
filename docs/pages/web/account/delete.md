---
name: Delete Account
url: /account/delete
access: private
---

Re-authenticated account deletion workflow removing learner profile, history, and session (`noindex`).

## Inside

    Account deletion page    # noindex; secondary/account management
      warning     = <irreversible deletion disclosure>
      form        = <current password re-authentication + explicit confirmation>
