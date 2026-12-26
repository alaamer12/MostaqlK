# Web & Academy Design Surface (`apps/web`)

> Public SSR website & interactive lesson academy (`MostaqlK.Web` `1.0.0`,
> `canary`, Astro + Bun + PocketBase).
> Route inventory:
> [`../../../docs/pages/web/index.md`](../../../docs/pages/web/index.md) ·
> Deployment & ops:
> [`../../../docs/steering/tech/web/index.md`](../../../docs/steering/tech/web/index.md).

## Design Implementation & Token Alignment

`apps/web` renders live server-side Astro templates styled directly from
modular Astro layouts and shared CSS rather than standalone HTML mockups:

- **Shared Design Identity:** Consumes the two-axis Mostaql / Nafezly brand hue
  - light/dark tokens documented in
  [`../../shared/css/tokens.css`](../../shared/css/tokens.css), keeping
  semantic state colors invariant across platforms.
- **Content & Safety Contracts:** All public, learner, staff studio, and system
  recovery pages (`/401`, `/403`, `/404`, `/500`, `/offline`, `/maintenance`,
  `/session-expired`) obey the Astro SSR rendering rules and release artifact
  bridge documented in
  [`../../../docs/steering/tech/web/delivery-summary.md`](../../../docs/steering/tech/web/delivery-summary.md).
- **Interactive Preview:** Run `bun run dev` inside `apps/web/` (with
  PocketBase configured) to preview live SSR pages alongside the
  [`../../index.html`](../../index.html) prototype studio.
