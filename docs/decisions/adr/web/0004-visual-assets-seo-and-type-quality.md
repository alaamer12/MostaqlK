# ADR 0004 — Visual System, Asset Recovery, SEO, and Type Quality

Status: Accepted. Date: 2026-11-27.

## Context

The supplied mockups define a warm editorial Arabic direction but contain
Base64 payloads, external CDN dependencies, contrast failures, unsafe preview
behavior, and simulated content. The delivery requires high fidelity,
accessible styling, recovered assets, strict TypeScript v7, and first-packet
SEO.

## Decision

### Assets and SCSS

1. Recover the seven unique JPEGs, optimize them, and remove Base64 from
   source. Use meaningful final names after visual inspection and record every
   transformation in the manifest.
2. Replace the unsandboxed same-origin download preview iframe with an
   optimized static image explicitly labeled illustrative.
3. Self-host licensed Almarai and El Messiri fonts; do not silently substitute
   Tajawal/Open Sans.
4. Use a downward-only SCSS chain: raw values → runtime tokens → vocabulary →
   system styles → feature-module styles.
5. Raw literals occur only in the values layer. Page files contain no styling.
6. Correct text/control contrast while preserving decorative platform colors.
7. Use closed variants/data attributes for finite styling choices and CSS
   variables for measured runtime values.
8. Register every new reusable web unit in `UNITS.md`.

### SEO

1. Use one server-side metadata funnel for every indexable route.
2. Emit Arabic title/description/canonical/OG/Twitter, one h1, headings, native
   images/alt, internal links, and justified JSON-LD in first HTML.
3. Generate sitemap/robots from the approved public route registry;
   private/system routes are noindex.
4. Enforce SEO data bounds upstream and at template boundaries with
   keyword-preserving gates and extreme-value tests.
5. Require unique substantive lesson content; no title-swapped doorway pages.
6. Measure with `seo_audit.py` against real production-preview URLs; never
   infer a 100 score.

### TypeScript

 1. Pin and verify TypeScript 7.0.x. No downgrade to satisfy tooling.
 2. Enable strict checking and prohibit `any`/unchecked casts at public
    boundaries.
 3. Treat PocketBase-generated types as DB truth. Validate external data with
    Zod/Action schemas before domain use.
 4. Use closed literal unions for platform/status/media/variant sets and
    exhaustive handling.
 5. Keep raw input, validated domain data, and patch/update shapes distinct
    where correlation matters.
 6. Mirror persisted invariants with DB constraints and shared negative tests.

## Alternatives Considered

| Option                                     | Benefit                        | Cost                                            | Verdict  |
| ------------------------------------------ | ------------------------------ | ----------------------------------------------- | -------- |
| Keep Base64/CDN mockups                    | Fast copy                      | Huge source, runtime dependency, unsafe preview | Rejected |
| One global stylesheet                      | Simple start                   | Monolith, override fights, page leakage         | Rejected |
| Client-injected SEO                        | Flexible UI                    | Empty first packet, crawler failure             | Rejected |
| Hand-written DB types                      | Easy editor use                | Schema drift                                    | Rejected |
| Token chain + generated types + server SEO | Maintainable, safe, measurable | More upfront structure/tests                    | Selected |

## Consequences

- Font acquisition/license evidence is required.
- Optimized assets may differ slightly from source; visual inspection is
  mandatory.
- SEO windows constrain CMS fields and require editorial validation.
- TypeScript 7 compatibility may expose Astro/Sass/tooling issues that must be
  fixed, not bypassed by downgrade.
- Mechanical SEO score is a floor; content truth and accessibility remain
  higher priorities.

## Verification

- Asset hashes/dimensions/optimized sizes and browser renders are recorded.
- Source contains no large Base64 or unsafe preview iframe.
- SCSS import/literal/page-style guards pass.
- Contrast tests meet WCAG AA for applicable text/controls.
- Strict TypeScript 7 check and production build pass.
- Every indexable route has a real SEO audit and sitemap/canonical/noindex
  tests.
- Lesson uniqueness and data-gate extreme fixtures pass.
