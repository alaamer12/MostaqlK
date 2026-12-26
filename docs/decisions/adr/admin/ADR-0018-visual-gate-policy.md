# ADR-0018 — Visual Gate: What the Mockup Governs and What the App Governs

| Field          | Value                                                                                                                                                                          |
| -------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Status         | Accepted                                                                                                                                                                       |
| Date           | 2026-12-01                                                                                                                                                                     |
| Deciders       | Agent, under the brief's §5 (mockup is the visual source of truth) and §6 (complete UI states); mockup-parity analysis in `.repertoire/agents/mockup-mobile-parity-analyst.md` |
| Technical area | Visual regression, responsive design, test evidence                                                                                                                            |
| Supersedes     | —                                                                                                                                                                              |
| Superseded by  | —                                                                                                                                                                              |
| Version        | 1.0.4.dev100 / build 105                                                                                                                                                       |

## Question the work asked

When the mockup and the UI contract disagree about what belongs on screen —
especially at 390px — which one does the visual gate enforce, and how does the
gate stop measuring its own mistakes?

## Context

The mockup is the design source of truth (brief §5). The delivered Admin also
has obligations the mockup does not draw: ADR-0009 requires every dashboard
page to expose the query-scope band, the freshness/staleness notice, the
partial-result notice and the analytics-limitations disclosure, because the
analytics contract cannot produce some series and the UI must say so rather
than show an empty chart.

At 1440px those bands are compact rows and the metric grid stays inside the
fold. At 390px the mockup simply has no design for them: its mobile page is
heading → cards → chart, with the `Production/Empty/Loading` switcher in the
header, which is a mockup authoring control and is forbidden in the product
(ADR-0009). Measured against that reference, `overview/mobile` scored edge
0.220 while pixel 0.934 and structure 0.960 passed — the two images were not
depicting the same page.

The parity analysis also found four defects in the measurement chain itself,
all confirmed byte-level: the diff heatmap was written to the wrong buffer
index, so every heatmap was 100% transparent; the mockup and approved reports
shared one filename, so the mockup scores were silently overwritten; nine of
twenty-two mockup baselines were full-page renders whose width did not match
their declared viewport, so the comparison cropped a desktop layout into a
mobile fold; and the loop asserted per pair, so the first mobile failure hid
the other ten. Desktop scores additionally leaned on the navigation rail, which
holds ~55% of the frame's edge magnitude.

## Options considered

- **Lower the mobile edge floor until it passes.** Rejected: that is tuning the
  instrument to hide the finding, and it would have stayed tuned after the
  underlying measurement bugs were fixed.
- **Drop the mockup comparison and keep only self-captured regression
  baselines.** Rejected: it removes the only check against the design source,
  which is exactly the fidelity requirement the brief states.
- **Force the mobile page to match the mockup by deleting the scope/status
  bands on phones.** Rejected: it would hide the freshness and capability
  contract on the device most used for a quick look, and ADR-0009 forbids it.
- **Split enforcement by what each reference can actually specify, and repair
  the measurement chain.** Chosen.

## Decision

1. The mockup comparison is **enforced at desktop** and **measured but not
   enforced at mobile**; every pair writes its own report
   (`mockup-parity-<route>-<breakpoint>.json`) so the mobile numbers stay
   visible in the evidence even though they do not fail the build.
2. Mobile is enforced by the approved implementation baselines (strict
   pixel/color/edge/region thresholds, geometry drift enforced) plus a
   **fold-composition assertion**: on every non-settings route at 390×844 the
   metric grid must begin inside the first viewport. That is a claim about the
   product, not about the mockup, and it cannot be satisfied by a page that
   buries data under controls.
3. All 22 comparisons run before the test asserts, so one failure no longer
   hides the rest.
4. `VisualParity.CompareAsync` refuses a baseline whose PNG width differs from
   its declared viewport. Mockup baselines are regenerated by
   `tools/MockupBaselines`, which renders the mockup at the exact viewport with
   DPR 1, reduced motion, animations disabled, and re-measures the DOM
   structure from the same render — so a reference cannot drift from its own
   numbers.
5. A difference image that stays a single flat color **while the comparison
   reports changed pixels** fails the gate. A blank heatmap over an identical
   pair is the correct result, not missing evidence; a blank heatmap over a
   pair that differs means the diff was never computed, which is the indexing
   bug this rule replaced.
6. Charts must be *painted*, not merely present: a populated chart panel must
   contain an `svg`/matrix/bridge/distribution surface, waited for rather than
   sampled, and a page reported `partial` must have at least one explicitly
   empty chart position or one missing-value cell.

## Consequences

- The mobile fold is now a product requirement with a test, and the Admin's
  mobile filter panel is a disclosure (open when a scope is active) so data
  starts on the first screen.
- "Reported, not enforced" is only safe because the mobile numbers are written
  to evidence every run; the delivery report must quote them rather than
  mention their existence in passing.
- Approved baselines are self-references and prove regression, not design
  agreement. They are hash-locked to the fixture they were captured from, and
  they must be re-anchored against a build other than the one under review
  before their pass is read as approval.
- The desktop rail's dominance of the edge score is a known weakness of the
  metric; the rail-excluded number is worth reporting in the evidence, and
  structural similarity plus the fold assertion are what actually guard layout.

## Reversal boundary

Restoring mobile mockup enforcement requires the design to actually specify the
mobile scope/status bands. Until then, changing this is a design decision for
the owner, not a test-tuning decision.
