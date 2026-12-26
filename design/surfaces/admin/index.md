# Admin Workbench Mockup & Codebase Reconciliation (`apps/admin`)

> Visual prototype for the Blazor Server Calm Sea Admin workbench
> (`MostaqlK.Admin` `1.0.11`, `canary`).
> Route inventory:
> [`../../../docs/pages/admin/index.md`](../../../docs/pages/admin/index.md) ·
> UI contract:
> [`../../../docs/decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md`](../../../docs/decisions/adr/admin/ADR-0009-admin-ui-and-state-contract.md).

## Mockup — playfile surface

Playfile layout under [`pages/`](pages/index.html): one HTML file per route,
shared
[`assets/admin-core.js`](pages/assets/admin-core.js) (shell, platform registry,
charts,
toast/modal/tooltip kits) + [`assets/admin.css`](pages/assets/admin.css) +
[`assets/states.js`](pages/assets/states.js) (the `?state=` registry that
drives the
gallery chips). [`pages/index.html`](pages/index.html) is the review dossier.

| File                                                                                                                                               | Scope                                                                                                                        | Status                                                             |
| -------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------ |
| `pages/index.html` + `pages/{overview,lifecycle,economics,skills,clients,freelancers,timing,content,scoring,telemetry,settings,parity,abuse}.html` | Multi-platform Calm Sea Admin v3.5 prototype (4 nav groups, 13 routes including proposed `/admin/parity` and `/admin/abuse`) | Reference prototype (`canary`; parity & abuse UI views `deferred`) |

## Live Codebase Reconciliation (mockup vs 5-Tier Domain)

The HTML mockup demonstrates multi-platform Calm Sea design concepts with
synthetic fixtures (`PLATFORMS`, `CAPABILITY_LABELS`, `NAV_GROUPS`). Where the
mockup diverges from live code (`sources/MostaqlK.Sources.*`,
`capabilities/MostaqlK.Capabilities/Core/`, `apps/admin/src/MostaqlK.Admin/`),
**live code is authoritative**:

1. **Registered Sources (`ISourceModule`):** Only **`mostaql`**
   (`sources/MostaqlK.Sources.Mostaql`) and **`nafezly`**
   (`sources/MostaqlK.Sources.Nafezly`) exist. Illustrative `upwork` entries in
   the mockup are design-only placeholders.
2. **Currency & Formatting:** Both `MostaqlSource` and `NafezlySource` declare
   `CurrencyIsoCode = "USD"` and `CurrencySuffix = "$"` (`Prefix` formatting
   `$100.00 - $250.00` on Mostaql vs `Suffix` `10 - 25 $` on Nafezly).
   Multi-currency normalization (`USD`, `SAR`, `EGP`, `EUR`, hourly, recurring)
   runs in `CanonicalValueNormalizer`
   (`capabilities/MostaqlK.Capabilities/Core/Canonical/`).
3. **Verified Capability Matrix (`SourceCapabilities` & `CapabilityManifest`):**
   - **Mostaql:** `HasExecutorInfo = false`, `HasSupervisedFlag = false`,
     `NeedsSessionForFullEnrichment = true`, `HasBidderRows = false` (default).
     `Exclusive`: `catalog_projects.project_type`,
     `catalog_projects.renewal_period`, `award_outcomes.auto_close_21d`.
     `Unsupported`: `bidder_profiles`, `bidder_profiles.price_and_duration`,
     `catalog_services`, `award_outcomes.executor_name`,
     `clients.owner_country`.
   - **Nafezly:** `HasExecutorInfo = true`, `HasSupervisedFlag = false` (not
     server-rendered anonymously per capture manifest §1.10),
     `NeedsSessionForFullEnrichment = false`, `HasBidderRows = true`
     (`NafezlyBidderParser`). `AuthenticatedOnly`:
     `bidder_profiles.price_and_duration`. `Exclusive`: `catalog_services`,
     `award_outcomes.executor_name`. `Unsupported`:
     `content_briefs.attachments`, `catalog_projects.project_type`,
     `catalog_projects.renewal_period`, `clients.owner_hire_rate`,
     `award_outcomes.auto_close_21d`.
4. **Live Routes vs Deferred Views:** `AdminPageCatalog`
   (`apps/admin/src/MostaqlK.Admin/Components/AdminPageCatalog.cs`) renders the
   11 active Admin routes (`overview`, `lifecycle`, `economics`, `skills`,
   `clients`, `freelancers`, `timing`, `content`, `scoring`, `telemetry`,
   `settings`), backed by `Core/Capabilities/`, `Core/Terminology/`,
   `Core/Canonical/`, and `FieldDriftLogger`
   (`runtime/MostaqlK.Runtime/Services/Diagnostics/`). Proposed UI routes
   `/admin/parity` and `/admin/abuse` remain **`deferred`**.
