# Units

This document is the **router** for the app's unit catalogs — the named,
reusable building
blocks that make up each surface (per
`docs/architecture/cross-platform-architecture.md`).
Each unit has one conventional name used everywhere in the codebase, regardless
of how it's
actually implemented per platform.

The catalog is split per app/surface. Add a new unit's row to the file that
owns the surface
it belongs to, in the same task that introduces it:

| Catalog                                  | Scope                                                                                                                                                                                                                                                                                                                                        |
| ---------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`units/maui.md`](units/maui.md)         | `apps/desktop` + `apps/mobile` MAUI clients (`packages/MostaqlK.Maui.Shared`) — Platform Components, Platform Concepts, Design System, block components & layout barrels, Windows host infrastructure, notifications, tray, startup flags, and the MAUI conventions (adding a unit, event lifetime, Windows constraints, Tajawal typography) |
| [`units/shared.md`](units/shared.md)     | Shared 5-tier libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`) — platform infrastructure, core helpers, settings scopes, source registry & pipeline, diagnostics, notification plumbing, secrets & session cookies                                                                                                           |
| [`units/admin.md`](units/admin.md)       | `apps/admin` Blazor Admin components, pages, and services                                                                                                                                                                                                                                                                                    |
| [`units/telegram.md`](units/telegram.md) | `apps/telegram` headless bot — pure `Core/` policies & wire codecs, `Ports/` contracts, `Application/` use cases, `Infrastructure/` adapters, `Hosting/` loops                                                                                                                                                                               |
| [`units/web.md`](units/web.md)           | `apps/web` Astro design-system units                                                                                                                                                                                                                                                                                                         |

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real
logic in place.
