# MostaqlK Design System & Interactive Prototype Studio

> Unified visual design reference and live interactive multi-surface HTML
> gallery for Desktop, Mobile, Admin, and Web.
> Styling & token architecture:
> [`../docs/architecture/styling-architecture.md`](../docs/architecture/styling-architecture.md)
> · Releases & channels: [`../docs/releases.md`](../docs/releases.md).

## Running the Interactive Prototype Studio

```sh
node design/serve.mjs
# or
bun design/serve.mjs
```

Opens [`index.html`](index.html) at `http://127.0.0.1:8123/` with interactive
surface switching (**Desktop** · **Mobile `390×844`** · **Admin** · **Web**),
**Source** toggle (`mostaql` | `nafezly`), **Theme** toggle (`light` | `dark`),
and **Channel** filter (`all` | `main` | `canary`).

## Studio Map

| Directory             | Index                                                    | Scope                                                                                                            |
| --------------------- | -------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| **Brand Assets**      | [`brand/index.md`](brand/index.md)                       | Source brand banners and visual identity guidelines                                                              |
| **Shared Design Kit** | [`shared/index.md`](shared/index.md)                     | Canonical CSS tokens (`tokens.css`), shared states (`states.css`), and URL-param controls (`studio-controls.js`) |
| **Desktop Surface**   | [`surfaces/desktop/index.md`](surfaces/desktop/index.md) | Windows MAUI Desktop mockups (`1280×800`, 9 live screens, source morph + D41 chrome)                             |
| **Mobile Surface**    | [`surfaces/mobile/index.md`](surfaces/mobile/index.md)   | Mobile MAUI Touch mockups (`390×844`, interactive multi-platform v4 prototype + parity screen baselines)         |
| **Admin Surface**     | [`surfaces/admin/index.md`](surfaces/admin/index.md)     | Calm Sea Admin workbench mockup & live capability reconciliation                                                 |
| **Web Surface**       | [`surfaces/web/index.md`](surfaces/web/index.md)         | Astro SSR public site & academy design entry                                                                     |
