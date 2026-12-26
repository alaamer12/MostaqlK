# Units catalogs

Per-app split of the unit catalog. [`../UNITS.md`](../UNITS.md) is the router
entry point
referenced by `AGENTS.md`; each file below owns one app or tier.

| Catalog                      | Owns                                                                                                                                                                                                                       |
| ---------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`maui.md`](maui.md)         | `apps/desktop` + `apps/mobile` MAUI clients (`packages/MostaqlK.Maui.Shared`) — Platform Components/Concepts, Design System, layout barrels, Windows host infrastructure, notifications & tray, startup flags, conventions |
| [`shared.md`](shared.md)     | Shared 5-tier libraries (`packages/`, `capabilities/`, `runtime/`, `sources/`) — platform infrastructure, core helpers, settings scopes, source registry/pipeline, diagnostics, notification plumbing, secrets & cookies   |
| [`admin.md`](admin.md)       | `apps/admin` Blazor components, pages, and security/resource services                                                                                                                                                      |
| [`telegram.md`](telegram.md) | `apps/telegram` Telegram bot units — core policies, ports, use cases, transport & persistence adapters                                                                                                                     |
| [`web.md`](web.md)           | `apps/web` Astro design-system units                                                                                                                                                                                       |

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real
logic in place.
