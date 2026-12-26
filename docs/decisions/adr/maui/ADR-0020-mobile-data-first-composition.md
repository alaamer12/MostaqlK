# ADR-0020 — Mobile Pages Lead With Data, Not With Controls

| Field          | Value                                                                                      |
| -------------- | ------------------------------------------------------------------------------------------ |
| Status         | Accepted                                                                                   |
| Date           | 2026-12-01                                                                                 |
| Deciders       | Agent, under the brief's §6 (every state designed) and §11 (responsive behaviour reviewed) |
| Technical area | Responsive composition, accessibility, visual-regression policy                            |
| Supersedes     | —                                                                                          |
| Superseded by  | —                                                                                          |
| Version        | 1.0.4.dev100 / build 105                                                                   |

## Question the work asked

At 390×844, what should a dashboard page put above the fold: the mockup's order
(header, then filters, then
data), or the data itself?

## Context

The mockup
(`docs/requirements/mostaql-scraper/mostaqlk_admin_production_dashboard_mockup-v2.html`)
is a
desktop design. Its mobile frames rearrange the same desktop blocks and contain
no design for the
query-scope band, the freshness/staleness notice, the partial-result notice or
the analytics-limitations
disclosure that ADR-0009 requires the product to expose. Composed in desktop
order at 390px, those blocks
plus two filter surfaces pushed the metric grid to y≈1040 in an 844px viewport
— the first number an admin
came for was below the screen.

Two filter surfaces stack on every scoped page: the shared `AdminFilterBar`
(source, date range, cohort) and
the page's own `AdminPageFilters` (six inputs on economics, two on clients).
The first fix collapsed only the
shared bar and the fold assertion still failed, because the page panel sits
above the grid too. Collapsing
both then exposed a third surface on telemetry (the pipeline status cards and
backlog table) and a false
positive on freelancers, whose capability-unavailable page has no metric grid
at all — both were visible only
because the gate now reports every route instead of the first one that fails.

## Options considered

- **Scale the controls down on phones.** Rejected: it treats a composition
  problem as a typography problem,
  and 320px-wide date inputs and select menus are not usable targets.
- **Move the controls behind a route (a "filter" sheet on demand).** Rejected
  for this delivery: it changes
  the interaction model the owner approved on desktop and adds a second
  navigation surface; ADR-0018 already
  records that mobile chrome has no design reference to be faithful to.
- **Collapse both filter surfaces into disclosures that open only when a scope
  is in effect, and render the
  metric grid before the status band on compact layouts.** Chosen. Nothing is
  removed, nothing is hidden from
  a user who has actually set a scope, and the ordering rule is expressible as
  an assertion.
- **Drop the fold assertion.** Rejected: it is the only mobile claim in the
  gate that is about the product
  rather than about pixels.

## Decision

On `AdminShellState.CompactLayout` (published by the shell once the browser
reports the viewport width):

- `DashboardPage` renders the metric grid before `AdminQueryStatus`, and the
  page's own extra controls
  (`@AdditionalControls`: telemetry pipeline status and backlog table) follow
  the grid instead of leading it.
- `AdminFilterBar` and `AdminPageFilters` both render their controls inside a
  `<details class="filter-disclosure">`
  whose summary reads "… (active)" exactly when a scope is set, and the element
  is `open` only then.
- The browser gate asserts, for every non-settings route at 390×844, that the
  page's first content block
  begins inside the viewport — the metric grid, or the state panel on a route
  whose capability is
  unavailable, which has no grid by design — and it records **every** offending
  route in one failure rather
  than stopping at the first.
- The same lead-with-the-headline rule applies to the two states that have no
  grid at all: an
  unavailable-capability page puts its state panel before the scope band, and
  an empty result puts its
  empty state before it, because on a phone "this cannot be answered" or
  "nothing matches this scope" is
  the thing the admin came to learn, not chrome that follows the data.

Desktop keeps the contract-first order that ADR-0009 composes, including
controls above data.

## Consequences

- A phone user sees numbers first and must open a disclosure to change scope.
  That is the intended trade:
  reading is the common case, re-scoping is the occasional one.
- The fold assertion is a product claim, so it survives a redesign of the
  mockup; the mockup comparison itself
  stays enforced at desktop only (ADR-0018).
- Compact layout is derived from the browser, not from CSS: a client whose
  interop never reports keeps the
  desktop composition. The disclosures are therefore an enhancement, never a
  requirement for reaching data —
  and the rail's `inert` rule was corrected the same wave for the same reason.
- Approved visual baselines depend on this composition. Any change to compact
  ordering invalidates the mobile
  baselines and requires the recapture step
  (`tools/admin-e2e.ps1 -CaptureVisualBaselines`).

## Reversal boundary

Reverting is three edits (`DashboardPage` ordering branch, the two
`filter-disclosure` wrappers) and a
baseline recapture. If a real mobile design is ever produced for this product,
this ADR should be superseded
rather than deleted: the fold assertion then becomes a design constraint with a
reference to compare against,
and ADR-0018's "mobile is not enforced against the mockup" clause stops being
true.
