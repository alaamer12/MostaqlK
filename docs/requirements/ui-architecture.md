# UI Architecture and View Design Sheets

This is the implementation contract for the unavailable `/pages` and `/architecture` skills, combined with PVC, the explicit branch matrix, and the approved page inventory.

## 1. Role and File Rules

| Role | Responsibility | Naming / placement |
|---|---|---|
| Page | Compose the Views that make up a route | `src/pages/**/*.astro`; no style blocks, no direct primitive composition |
| View | Read facts and select one Rendition | `src/features/<feature>/views/<Name>View.astro` |
| Rendition | One complete props-only render | Colocated `<Name>Rendition.astro`; never reads facts |
| Component | One purposeful user-facing function | Feature `components/` or global `src/components/` when purpose-agnostic |
| Decoration | Explain/support content | Feature `decorations/`; may be colocated |
| Aligner | Positional Decoration | No separate tier; implemented within surrounding Decoration |
| UI Element | Feature-blind primitive | `src/ui/base/` then `src/ui/adaptive/` |
| Fact source | Return data, never render | `src/features/<feature>/facts/<Name>Fact.ts` or server service module |

Additional rules:

- `ui/base` names the framework primitive once. `ui/adaptive` adds the design skin. Components import adaptive only.
- No feature imports another feature's private `components/`, `views/`, or `facts/` tier.
- Global-Local feature tiers exist to serve all Views in that feature. A file shared only by sibling Renditions stays colocated and uses an underscore prefix if a name is needed.
- No rendering file uses a `State` or `Condition` suffix.
- Pages have no `<style>`, `@use`, token references, hex values, or ad hoc class tweaks.
- A missing look is a named adaptive/component variant gap, not a page override.
- Server facts live beside server repositories. Browser islands own only their local interaction facts.
- Browser enhancements use processed local `.ts` entry files. A `nonce` or `is:inline` attribute on an executable `<script>` opts out of Astro processing and is forbidden; JSON-LD is the only nonced inline script.

## 2. Planned Source Structure

```text
src/
  pages/                    thin route composition only
  layouts/
    BaseLayout.astro        document + metadata slot + AppShell
  ui/
    base/                   framework named once
    adaptive/               feature-blind skins and accessible primitives
  components/               global purposeful shell/navigation components
  features/
    marketing/              home/about/download views and decorations
    lessons/                catalog/watch/progress facts, views, components
    accounts/               auth/onboarding/profile/security/deletion
    studio/                 staff shell, content/release/taxonomy management
    contact/                contact form and support guidance
    legal/                  privacy/terms/cookies
    system/                 error/offline/maintenance/session outcomes
  lib/
    env/                    validated server/public configuration
    pocketbase/             server-only client/auth/collection access
    repositories/           typed data access and ownership filters
    domain/                 transforms, validation, errors
    metadata/               one SEO funnel
    session/                cookie/session/CSRF/origin helpers
    mail/                   server-only SMTP delivery
  actions/                  typed Astro Actions
  styles/
    _values.scss            raw literals only
    _tokens.scss            runtime CSS custom properties
    _vocabulary.scss        token aliases/mixins/functions
    system/                 adaptive/component styles
    features/               module-private styles
    global.scss             imports tokens once + base/reset
```

Astro route files may pass route parameters to a route-level View. That View consults facts, builds metadata from the resolved domain record, and passes data to nested Renditions. This preserves the Page/View fact seam while allowing dynamic SSR metadata.

## 3. Global Composition

```text
BaseLayout
└── AppShell (Global Component)
    ├── SiteHeader (Component: navigation)
    │   ├── BrandLink (Decoration/Aligner)
    │   ├── PrimaryNavigation (Component)
    │   └── AccountNavigation (Component)
    ├── Page content slot
    └── SiteFooter (Decoration)
```

`AppShell` may consume session/navigation facts and is therefore implemented as a View-backed shell if it branches on identity. Header navigation never receives a PocketBase token. Mobile navigation uses a real disclosure with keyboard/focus behavior and no-JS accessible fallback.

## 4. Marketing / Home and About Design Sheet

### Scope

Route `/` and `/about`. Purpose: explain the academy and desktop product accurately and route visitors to lessons/download/contact.

### Behavior

- Platform selection changes brand emphasis and associated description.
- Lesson cards are real links; no simulated playback on home.
- Download CTA opens `/download`.
- No sign-in is required to read.
- Failure of an optional content section does not fabricate data.

### Facts

| Fact | Created or read | Owner |
|---|---|---|
| Published platforms | Read | Marketing server fact |
| Published lesson summaries | Read | Lessons server fact |
| Site configuration | Read | Config fact |
| Active platform | Create | PlatformRail browser island; URL/state-safe |

### Branches

Default success, partial content, backend error. Static about has default only.

### Composition

```text
HomePage
└── HomeRouteView
    ├── HeroView
    │   ├── HeroCopy (Decoration)
    │   ├── LearningAction (Component)
    │   └── DownloadAction (Component)
    ├── PlatformRailView
    ├── LessonPreviewView
    │   └── LessonCard (Decoration/Component)
    ├── HowItWorksView
    │   └── StepItem (Decoration)
    └── ProductBridgeView
```

### Placement and primitives

Marketing Views/Decorations are feature-local. LessonCard is owned by Lessons and exposed through a documented public contract, not imported from a sibling's private internals. Primitives: adaptive Button, Link, Container, SectionHeading, Badge, Card, Icon.

### Acceptance

One h1; raw HTML includes all lesson links; accurate Windows/MostaqlK scope; mobile rail is keyboard operable; no page styling.

## 5. Catalog and Watch Design Sheet

### Scope

Routes `/lessons` and `/watch/[slug]`. Purpose: discover and consume all six lessons with guest-local or learner-cloud progress.

### Behavior

- Catalog search/filter/sort/pagination use server-validated query data.
- Watch text is public and server-rendered.
- Real media is optional and schema-driven; text-first is a complete branch.
- Guest progress/bookmarks use local storage with an explicit failure branch.
- Cloud writes require auth and owner-scoped rules.
- Sign-in preserves a safe return to the intended lesson/sync action.

### Facts

| Fact | Created or read | Owner |
|---|---|---|
| Catalog query/result | Read | Catalog server fact |
| Published lesson/chapters | Read | Watch server fact |
| Learner activity/bookmark | Read/create | Watch server fact |
| Guest progress/bookmark | Create/read | Progress browser island |
| Network condition | Read | Progress browser island |
| Action feedback | Create | Progress browser island |

### Branches

Catalog: initial/loading/success/empty/partial/error/stale. Watch: success/not-found/error plus media unavailable/loading/ready/error. Progress: guest-local/storage-error/cloud-loading/success/error/offline/stale/unauthorized-for-write.

### Composition

```text
LessonsPage
└── CatalogRouteView
    ├── CatalogHeaderView (Decoration + result count)
    ├── CatalogControls (Component)
    ├── LessonGridRendition
    │   └── LessonCard
    └── CatalogFeedbackRendition

WatchPage
└── WatchRouteView
    ├── LessonHeaderView
    │   ├── Breadcrumbs (Decoration)
    │   └── LessonProgress (Component)
    ├── LessonContentRendition
    │   ├── LessonMediaView
    │   ├── ChapterNavigation (Component)
    │   └── LessonBody (Decoration/Component)
    └── RelatedLessonsView
```

### Placement and primitives

Catalog/watch Renditions stay with their View. `LessonCard` is feature-wide because catalog, home, history, and studio preview may consume it through a stable interface. Progress island is local to Watch. Primitives: adaptive Button, Link, Badge, Card, Input, Select, Pagination, Progress, Skeleton, Alert, Dialog/Disclosure.

### Acceptance

All six unique routes; no fake player; progress persists in correct scope; cross-user access fails; no hydration gate around text; SEO contract holds.

## 6. Download and Contact Design Sheet

### Scope

Routes `/download` and `/contact`. Purpose: distribute verified release artifacts and receive real support messages.

### Behavior

- Download reads a published release record and never invents one.
- Checksums/URLs/sizes come from verified release data.
- Contact validates, rate-limits, persists, and invokes SMTP server-side.
- Honeypot bots receive a safe non-enumerating response.
- Success means the documented persistence/delivery outcome actually occurred.

### Facts

| Fact | Created or read | Owner |
|---|---|---|
| Published release | Read | Marketing server fact |
| Contact configuration | Read | Contact server fact |
| Contact submission feedback | Create | Contact form island/server action |

### Branches

Download: success/unavailable/error. Contact: initial/invalid/submitting/success/failure/retry/rate-limited.

### Composition

```text
DownloadPage
└── DownloadRouteView
    ├── ReleaseSummaryView
    ├── ArtifactList (Component)
    ├── IntegrityDetails (Decoration/Component)
    ├── ProductPreview (Decoration)
    └── DownloadFaqView

ContactPage
└── ContactRouteView
    ├── ContactGuidanceView (Decoration)
    ├── ContactFormView
    │   └── ContactFormRendition
    └── RecoveryGuidanceView (Decoration)
```

### Placement and primitives

Contact form is a purposeful Component, not a generic primitive. Form fields remain adaptive UI Elements. Primitives: Button, Input, Textarea, Select, Checkbox, Alert, FieldError, StatusRegion, Skeleton.

### Acceptance

Verified release metadata only; no unsafe iframe; contact row and SMTP evidence exist; no privileged data in responses; no-JS submission works.

## 7. Account Design Sheet

### Scope

Sign-in, sign-up, recovery guidance, onboarding, profile, history, security, deletion.

### Behavior

- Email/password only; no verification or automated reset claims.
- Session established server-side through HttpOnly cookie.
- Onboarding is authenticated and saves real preferences.
- Profile/history show owner-scoped real records.
- Password change requires current password.
- Deletion requires reauthentication and explicit confirmation.

### Facts

| Fact | Created or read | Owner |
|---|---|---|
| Session | Read | Auth middleware/session fact |
| Own profile/preferences/activity | Read | Account server facts |
| Auth/preference/password/delete feedback | Create | Account action/form owner |

### Branches

Each form: initial/invalid/submitting/success/failure. Protected Views add loading/unauthorized/expired. Profile/history add empty/partial/error. Deletion adds forbidden-on-wrong-password and destructive-success.

### Composition

```text
ProfilePage
└── ProfileRouteView
    ├── ProfileSummaryView (Decoration)
    ├── PreferenceFormView (Component)
    ├── LearningSummaryView
    └── AccountActionsView
        ├── HistoryAction
        ├── SecurityAction
        └── DeleteAccountAction
```

### Placement and primitives

Account facts and components are feature-local. No studio imports. Primitives: Input, PasswordInput, Button, Checkbox, Alert, Card, Tabs/Disclosure, Dialog, Progress, EmptyNotice.

### Acceptance

No token in browser storage; safe return paths; owner isolation; current-password checks; no fake verification/reset; all private responses noindex.

## 8. Studio Design Sheet

### Scope

Staff sign-in, dashboard, lessons, taxonomy, releases.

### Behavior

- Separate staff auth collection.
- Studio guard runs before data rendering.
- CRUD operations use validated Actions and staff-only repositories/rules.
- Draft/published status is explicit.
- Publish validation requires complete accurate content/release metadata.
- Destructive deletion requires confirmation.
- Staff cannot read contact messages or provision staff.

### Facts

| Fact | Created or read | Owner |
|---|---|---|
| Staff session | Read | Studio guard/session |
| Lessons/taxonomy/releases | Read | Studio server facts |
| Mutation feedback | Create | Issuing editor form/action |

### Branches

Guard: authorized/unauthorized/forbidden/expired. Lists: loading/success/empty/partial/error. Editors: loading/initial/invalid/submitting/success/failure/not-found/conflict. Delete: initial/submitting/success/failure.

### Composition

```text
StudioLessonsPage
└── StudioRouteView
    ├── StudioGuard
    │   └── StudioShell
    │       ├── StudioNavigation (Component)
    │       └── LessonManagerView
    │           ├── LessonFilters (Component)
    │           ├── LessonTableRendition
    │           └── CreateLessonAction
```

### Placement and primitives

All studio Views/Components are feature-local. Shared primitives remain adaptive and feature-blind. Primitives: Button, Input, Textarea, Select, Checkbox, Table, Pagination, Badge, Alert, Dialog, Skeleton, FormField.

### Acceptance

Learner token denied; draft content hidden publicly; real CRUD/persistence; no contact/staff controls; validation and conflict recovery work.

## 9. Legal, FAQ, and System Design Sheet

### Scope

FAQ, privacy, terms, cookies, 401/403/404/500/session-expired/offline/maintenance.

### Behavior

- FAQ accordions work without JS and schema matches visible Q&A.
- Legal content is version-controlled and accurate to deployment.
- System pages are safe, useful, correctly statused, and noindex.
- Maintenance does not depend on database availability.

### Facts

Static content/config only. Offline shell may read network condition. Error route may read status code passed as a prop, not protected data.

### Branches

FAQ default/empty filter. System fixed branch by status. Offline offline/restored. Maintenance fixed.

### Composition

```text
ErrorPage
└── ErrorRouteView
    └── ErrorRendition
        ├── ErrorExplanation (Decoration)
        └── RecoveryActions (Component)
```

### Placement and primitives

System/legal Decorations are feature-local. Primitives: Container, SectionHeading, Button, Link, Alert, Disclosure, EmptyNotice.

### Acceptance

Correct HTTP statuses; no internal details; useful links; legal claims match reality; no fabricated compliance statements.

## 10. Styling Contract

- `_values.scss`: raw colors, spacing, radii, type sizes, shadows, motion.
- `_tokens.scss`: emits role-named CSS custom properties once.
- `_vocabulary.scss`: token aliases, mixins, focus/reset helpers, no raw literals.
- `system/`: adaptive primitive skins and named variants.
- `features/`: module-private expressive classes, token consumption only.
- `global.scss`: token import once, font faces, reset/base elements, no component soup.
- Runtime values such as progress percent enter as a CSS variable on the owning element.
- Finite variants use closed TypeScript unions/data attributes. No `bg-${x}` call-site construction.
- Platform color morphing uses `[data-platform]` or a closed class mapping owned by the skin.
- Pages contain zero styling.

## 11. Primitive Inventory to Register in `UNITS.md`

When introduced, register at least:

- App Container / Section
- App Button
- App Link
- App Card
- App Input / Textarea / Select / Checkbox
- App Field / FieldError
- App Badge
- App Alert / StatusRegion
- App Skeleton
- App EmptyNotice
- App Pagination
- App Disclosure / Accordion
- App Dialog / ConfirmDialog
- App Tabs
- App Progress
- App Breadcrumbs
- App Table
- App SiteHeader / SiteFooter shell units
- App Toast
- App PlatformBadge / LessonCard (feature components if promoted reusable)

`UNITS.md` must distinguish web units from existing MAUI units and record mechanism, base type, purpose, and status.

## 12. Mechanical Verification

- Run PVC's `check_pvc.py` against `src`, understanding that Astro files may need documented adaptation.
- Add project checks for no page-local style syntax, no raw color literals outside `_values.scss`, no dynamic token class construction, and no `State`/`Condition` rendering filenames.
- Verify import graph: pages → views → components → adaptive → base; no upward or cross-feature private imports.
- Review each View against `state-matrix.md`.
- Browser-test the role tree, not just compilation: one h1, logical landmarks, correct Rendition selection, keyboard access, and no hydration-only content.
