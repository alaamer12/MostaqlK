# Web & Academy Product Scope (`apps/web`)

> Product boundaries for the standalone Astro SSR web platform (isolated from
> `.NET`; versions & channels: [`../../../releases.md`](../../../releases.md)).
> Full delivery snapshot:
> [`../../tech/web/delivery-summary.md`](../../tech/web/delivery-summary.md).

## Confirmed Product Boundary

- **Public Academy & Marketing:** Arabic-first landing, `/lessons` catalog
  (Mostaql, Nafezly, Upwork, Hareef taxonomy), `/watch/[slug]` structured
  multi-chapter lessons, `/faq`, `/about`, and `/contact` (support +
  password-recovery guidance).
- **Verified Desktop Download Bridge (`/download`):** Exposes verified Windows
  Desktop release artifacts (`EXE`/`ZIP`), byte sizes, SHA-256 checksums, and
  verification instructions. Does not expose unverified mobile builds or cloud
  project dashboards.
- **Learner Accounts (Optional):** Guests browse and track local progress
  freely; optional email/password accounts sync preferences, progress, and
  bookmarks in PocketBase (`/onboarding`, `/profile`, `/profile/history`,
  `/profile/security`, `/account/delete`).
- **Staff Editor Studio (`/studio/*`):** Separate `staff` auth collection
  managing lessons, chapters, taxonomy, and release metadata; contact triage
  and staff provisioning remain superuser-only.
- **Legal Honesty:** Brand-only legal wording in `/privacy`, `/terms`, and
  `/cookies` — zero fabricated company registration or compliance claims.
