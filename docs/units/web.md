# Units — Web (`apps/web`)

Catalog of the Astro design-system units under `apps/web/src/ui/`,
`components/`, and
`features/`. Web units do not inherit or duplicate MAUI units. The MAUI client,
shared
libraries, and Admin catalogs are [`maui.md`](maui.md),
[`shared.md`](shared.md), and
[`admin.md`](admin.md); the router is [`../UNITS.md`](../UNITS.md).

Status legend: `Scaffold` = stub only, no real logic yet. `Implemented` = real
logic in place.

## Web UI — Astro Design System

Location: `apps/web/src/ui/base/` → `apps/web/src/ui/adaptive/` →
`apps/web/src/components/` / `apps/web/src/features/`. Base units name the HTML
mechanism once; adaptive units own the Arabic RTL skin and closed variants. Web
units do not inherit or duplicate MAUI units.

| Unit                              | Base type                                  | Purpose                                                                                                                                           | Status      |
| --------------------------------- | ------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------- | ----------- |
| `AppContainer`                    | CSS container class                        | Responsive page width and narrow reading measure.                                                                                                 | Implemented |
| `AppButton`                       | `ButtonBase` (`button`) / `LinkBase` (`a`) | Primary, secondary, ghost, and danger actions with size/block variants and disabled semantics.                                                    | Implemented |
| `AppLink`                         | `LinkBase` (`a`)                           | Consistent inline action link with accessible current/rel/target props.                                                                           | Implemented |
| `AppCard`                         | `CardBase` (`div`)                         | Default, interactive, and flush surfaces.                                                                                                         | Implemented |
| `AppInput`                        | `InputBase` (`input`)                      | Text, email, password, search, URL, number, date, and file inputs with invalid state.                                                             | Implemented |
| `AppTextarea`                     | `TextareaBase` (`textarea`)                | Multiline form input with invalid state.                                                                                                          | Implemented |
| `AppSelect`                       | `SelectBase` (`select`)                    | Native accessible select skin.                                                                                                                    | Implemented |
| `AppChoice`                       | native checkbox + label                    | Large touch-friendly onboarding/filter choice with checked skin.                                                                                  | Implemented |
| `AppField`                        | `label` + hint/error slots                 | Label, required marker, hint, and field-error association contract.                                                                               | Implemented |
| `AppBadge`                        | `span`                                     | Neutral, platform, positive, warning, and danger labels.                                                                                          | Implemented |
| `AppAlert`                        | `div` with live-region role                | Info, success, warning, danger, and neutral feedback.                                                                                             | Implemented |
| `AppEmptyNotice`                  | content block                              | Empty/error outcome with title, description, and action slot.                                                                                     | Implemented |
| `AppProgress`                     | ARIA progressbar                           | Determinate progress with runtime CSS custom property.                                                                                            | Implemented |
| `AppBreadcrumbs`                  | `nav` + ordered list                       | Current-page-aware breadcrumb trail.                                                                                                              | Implemented |
| `AppDisclosure`                   | native `details` / `summary`               | No-JavaScript accessible accordion/disclosure.                                                                                                    | Implemented |
| `AppPagination`                   | `nav` + links                              | Query-preserving pagination with current/prev/next semantics.                                                                                     | Implemented |
| `AppIcon`                         | inline SVG                                 | Closed heroicon-style glyph set; decorative by default, no external icon font/CDN.                                                                | Implemented |
| `AppResponsiveImage`              | native `img`                               | Verified recovered WebP families with explicit dimensions, `srcset`, and `sizes`.                                                                 | Implemented |
| `LessonCard`                      | feature `article`                          | Public lessons contract used by catalog, home, history, and studio previews; real duration/platform/topic/level and responsive recovered artwork. | Implemented |
| `ProgressController`              | client TS controller                       | Guest-local and authenticated cloud progress/bookmarks with offline, storage, CSRF, invalid, unauthorized, and feedback branches.                 | Implemented |
| `AppSkeleton`                     | CSS skeleton block                         | Reduced-motion-aware loading placeholder class.                                                                                                   | Implemented |
| `AppTable`                        | semantic table + scroll wrapper            | Responsive studio data tables.                                                                                                                    | Implemented |
| `AppSiteHeader` / `AppSiteFooter` | shell components                           | Global navigation, account actions, mobile no-JS disclosure, and legal/product footer.                                                            | Implemented |
| `AppShell`                        | layout component                           | Skip link, optional studio shell, header/content/footer composition.                                                                              | Implemented |
| `AppToast`                        | client island                              | Pending implementation for non-blocking action feedback.                                                                                          | Scaffold    |
| `AppDialog`                       | native dialog/client island                | Pending implementation for destructive confirmation.                                                                                              | Scaffold    |
| `AppTabs`                         | links/disclosure                           | Pending implementation where true tab semantics are required.                                                                                     | Scaffold    |

Feature-specific units such as `LessonCard`, `PlatformRail`,
`ProgressController`, contact/auth forms, and studio editors remain under their
owning feature and are not promoted into the adaptive primitive tier.
