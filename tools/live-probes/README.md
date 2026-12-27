# tools/live-probes — live running-test probes

Four independent live probes that capture **ground-truth DOM evidence** from the four
freelance sources before any production parser is written or trusted. They exist so
selector work is verified against the real sites, never guessed.

Implements `sources-upwork-elharefa-plan.md` Phase 1.

## Layout

```
tools/live-probes/
  engine/ProbeEngine.cs   shared file-based C# probe engine (.NET 10+ file-based app)
  mostaql-probe.ps1       Tier 1 (HttpClient)   - baseline, already-scraped source
  nafezly-probe.ps1       Tier 1 (HttpClient)   - baseline, already-scraped source
  elharefa-probe.ps1      Tier 1 (HttpClient)   - NEW source, unverified selectors
  upwork-probe.ps1        Tier 2 (Cffi)         - NEW source, Loxifi Chrome152 only
  run-all.ps1             runs all four in plan order, prints pass/fail table
  README.md               this file
```

Each `<source>-probe.ps1` is a thin wrapper: it carries the per-source config
(listing URL, detail-link patterns, card XPath, canonical/attribute-row selector
seeds, skill href hints) as JSON and invokes the shared engine via
`dotnet run engine/ProbeEngine.cs`. The probes are independent — any one runs alone.

## Two-stage contract (every probe)

1. **Listing** — fetch the listing page, reject bot/challenge pages, discover *all*
   project detail links, extract listing cards, and dynamically select the
   first/latest live project URL. **No project URL is ever hardcoded.**
2. **Detail** — fetch that discovered detail page and losslessly harvest every
   displayed field: canonical fields (config XPaths), sectioned label/value
   attribute rows, meta tags, JSON-LD (flattened), skills, profile links, and an
   `unmappedTextBlocks` audit of every remaining visible text block.

## Outputs (gitignored `scratch/live-probes/<source>/`)

| File | Contents |
|---|---|
| `listing.html` / `detail.html` | raw HTML captures — reusable as offline fixtures and parser test fixtures |
| `detail-api.json` | raw JSON-API response (only when `detailApiUrlTemplate` is configured, e.g. elharefa) |
| `listing.json` | discovered detail URLs + per-card text/links/images |
| `detail.json` | canonical fields, `attributes[]`, `ownerAttributes[]`, skills, meta, JSON-LD, unmapped blocks |
| `field-inventory.json` | normalized key/label/section/sample/valueKind catalog — seeds `source_attribute_definitions` (schema v15) |
| `summary.txt` | status, latency, transport tier, counts, exit code |
| `probe-config.json` | the exact config the engine ran with |

## Usage

```powershell
# All four, plan order (mostaql+nafezly first, then elharefa+upwork)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\live-probes\run-all.ps1

# One probe
powershell -NoProfile -ExecutionPolicy Bypass -File tools\live-probes\mostaql-probe.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\live-probes\upwork-probe.ps1

# Overrides
...\mostaql-probe.ps1 -ListingUrl "https://mostaql.com/projects?x=1"
...\upwork-probe.ps1  -ListingUrl "https://www.upwork.com/nx/search/jobs?sort=recency&page=2"

# Offline re-parse of saved captures (no network)
...\mostaql-probe.ps1 -OfflineListingHtml .\listing.html -OfflineDetailHtml .\detail.html -OfflineDetailUrl "https://mostaql.com/project/123-x"
```

## Verified ground truth (live runs, 2026-12-26)

Findings that Phase 2+ must respect — they override plan assumptions where they differ:

- **mostaql.com** — Tier 1 works. `/projects` listing → `/project/{id}-{slug}` details.
  Meta panel `#project-meta-panel .meta-row > .meta-label + .meta-value` yields
  status/publish-date/type/budget/duration; owner stats arrive as plain `table tr`
  (registration date, hire rate, open projects); schema.org JobPosting JSON-LD is
  embedded (baseSalary, datePosted, applicantLocationRequirements). Skills/proposal
  badges render inside bid rows.
- **nafezly.com** — Tier 1 works. `/projects` listing → `/project/{id}` details.
  Detail meta card rows are `div.row` leaves carrying `text-right` label +
  `font-1` value cells; rich schema.org JSON-LD (3 blocks); skills are loose anchors
  under `/projects/skill/`.
- **elharefa.com** — **NOT an HTML site.** Angular SPA: every route returns the same
  ~19 KB app shell. Public data lives on `api.elharefa.com` (no auth for reads):
  - listing (production) = paginated `GET api.elharefa.com/jobs?Index={i}&Size={n}`
    — every item carries the complete job payload, so discovery needs zero
    per-job calls. *(Amended 2026-12-27: an earlier probe note claimed this
    endpoint hangs; it was wrong — `Index`+`Size` together work fine.)*
  - listing (this probe) = `jobs-sitemap.xml` (`<loc>` → `/en|ar/jobs/o/{slug}`)
    still works and remains the probe's permalink-discovery path.
  - detail = `GET /jobs/find-by-permalink/{slug}` → complete job JSON
    (budgetFrom/To, currency, jobType, experience, commitment, duration, deadline,
    totalProposals, commission, tax, timestamps, ownerId). `permaLink` contains
    Arabic text — always `Uri.EscapeDataString` it.
  - `/jobrequests*` and `/clients/{id}` are **401 auth-gated** — owner attributes
    are not publicly reachable; the probe records `ownerId` only.
  Production implication: Elharefa needs a **JSON-API fetcher**, not an HTML parser
  (shipped: `sources/MostaqlK.Sources.Elharefa`, primary HttpClient path +
  admin-only Playwright fallback seam `ops.sources.elharefa_fallback.enabled`).
- **upwork.com** — Tier 2 CFFI **required and sufficient**. `nx/search/jobs` listing
  returns real job tiles (~50 `/jobs/{slug}_~{id}` links); the detail page 403s on a
  fresh client but **200s when the same client/session is reused** (WAF clearance
  cookies). The engine therefore keeps one `CurlClient` per probe run. Detail DOM is
  real content (title, $/hr budget, duration, experience level, client spend/hires,
  proposal stats, skills) — `job-details--label/value` seed selectors did NOT match;
  Phase 3 must re-derive selectors from `detail.html`.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | pass — listing + detail fetched, detail links discovered, fields harvested |
| 1 | error — fetch/parse failure (see `summary.txt`) |
| 2 | anti-bot — challenge/block page detected (Cloudflare, PerimeterX, DataDome, Incapsula, HTTP 403/429/503) |
| 3 | no detail links discovered on the listing page |

## Transport tiers

- `requests` probes use `HttpClient` with a desktop Chrome UA — matches production
  `TransportTier.Requests`.
- `upwork` uses `transport: "cffi"` → `Loxifi.CurlImpersonate` `CurlClient`
  (`BrowserProfile.Chrome152`) — matches production `TransportTier.Cffi`.
  `Loxifi.CurlImpersonate` is referenced **only** inside `engine/ProbeEngine.cs`,
  never in `sources/*` (vendor wall preserved).

## Engine modes

- **HTML mode** (default): sitemap-free listing DOM + detail DOM harvest.
- **`listingKind: "sitemap"`**: listing URL is an XML sitemap; detail links are
  `<loc>` URLs filtered by `detailLinkPatterns`.
- **`detailApiUrlTemplate`**: detail stage fetches JSON instead of HTML;
  `{permalink}` is replaced by the last path segment of the discovered detail URL.
  Every leaf field is flattened into `attributes[]`/`ownerAttributes[]`
  (section guessed from key names), and `canonicalJson` maps friendly output keys
  to JSON field names. Used by elharefa — see ground truth above.

## Selector discipline

`mostaql`/`nafezly` configs are seeded from the verified production selector
vocabularies (`MostaqlSelectors`, `NafezlySelectors`). `elharefa`/`upwork` configs
are **unverified seeds** — the live run exists to replace guesses with evidence.
Never hand-edit a probe selector without a corresponding `listing.html`/
`detail.html` capture proving it.

## Requirements

- .NET SDK 10+ (file-based apps; repo pins 11)
- First run restores `HtmlAgilityPack@1.12.4` + `Loxifi.CurlImpersonate@2.0.3`
  (same versions as `Directory.Packages.props`)
- Live runs need outbound network access to the four sites
