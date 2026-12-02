# Requirement interrogation record — what was asked, what the owner answered

This is the evidence for the brief's §2 ("GRILL ME FIRST") and its definition-of-done item 2 ("all
necessary questions have been resolved"). Each entry is a decision the owner made, not one the agent
inferred, and each names the downstream work it unblocked. Dates are absolute; the build tag at the time
was 1.0.4.dev100 / build 105 (the tag was set later, for the delivery wave, and is stated once here rather
than per question).

| # | Question put to the owner | Options offered | Answer | What it decided |
|---|---|---|---|---|
| 1 | Does the Blazor Admin replace the MAUI desktop app, or does the existing desktop keep shipping while the shared logic is extracted? | (a) refactor the existing app into a shared Engine and keep MAUI desktop as an independently shipped runtime; (b) build the Admin as the only product and retire the desktop | **(a)** — "the requirements fucking says you will refactor and do blazor with our existing desktop" | The extraction shape: `src/MostaqlK.Engine` (net10.0, platform-neutral) referenced by both `MostaqlK.csproj` (MAUI) and `src/MostaqlK.Admin` (Blazor Server). ADR-0002. |
| 2 | How many administrator accounts, and is there a non-administrative role? | (a) exactly one administrator, no public registration, no Viewer role; (b) multi-role with registration | **(a)** single administrator | No registration surface, one `Administrator` role policy, `AdministratorBootstrap` as the only account path, and the assembly-wide route-authorization test. ADR-0008. |
| 3 | Does the Admin start from the existing desktop data store or from a fresh isolated store? | (a) fresh isolated store; (b) read the desktop's SQLite directly | **(a)** fresh isolated store | `admin_live.db` as the Admin's operational authority with its own migrator, and ingestion as the only route data gets in. ADR-0003. |
| 4 | May live validation use authenticated Mostaql credentials? | (a) only with securely configured authorized credentials; (b) treat anonymous reach as sufficient | **(a)** credentials required for live | Anonymous discovery is what the live suite may claim; authenticated ingestion is reported as **not executed** because none are configured. ADR-0012. |
| 5 | What is the primary deployment target? | (a) Railway; (b) generic container, Railway incidental | **(a)** Railway primary | `Dockerfile` + `railway.json` + the operator runbook, the single-replica constraint, `/data` volume and `PORT` handling. ADR-0011. |
| 6 | Background jobs: Hangfire, or the in-process scheduler the requirement docs also describe? | (a) adopt Hangfire and fix the documents that contradict it; (b) keep an in-process loop | **(a)** Hangfire, fix the docs | Hangfire as the sole recurring scheduler with dedicated SQLite storage, plus ADR-0014 recording the single-replica lock workaround, and the contradicting requirement text left as received with the deviation recorded. |
| 7 | DuckDB 2.0 is a preview line; pin the tested preview or float to latest? | (a) pin the tested preview (`2.0.1-preview.1`); (b) latest stable DuckDB 1.x; (c) floating latest preview | **(a)** pin the tested preview | `DuckDB.NET.Data.Full` pinned, with the exception and its expiry conditions written down. ADR-0015. |
| 8 | When the Admin's proxy trust ranges are left at their shipped defaults, should it warn or refuse? | (a) start and warn; (b) refuse to start | **(a)** warn (agent decision, surfaced) | A Production warning naming the forgeable-header risk in `Program.cs`, rather than a hard failure that would break an operator's first deploy. |

## What was deliberately not asked

Things the brief or the codebase already answered, so putting them to the owner would have been the
agent handing back work it owned: the UI stack (Blazor Server, MudBlazor, ApexCharts, from the imported
requirement docs), the visual reference (the supplied v2 dashboard mockup), storage authority
(SQLite authoritative, DuckDB rebuildable — already implied by the analytics requirement), source
neutrality (Mostaql, Nafezly and future sources must all work), and the responsive/interaction fidelity
bar (near-pixel reproduction of the mockup, all states designed).

## Still open for the owner

- `AGENTS.md` instructs every agent to read `UNITS.md` at the repository root; in this worktree the
  catalog is `docs/UNITS.md`. The rulebook is the owner's file, so the reference was reported rather than
  silently rewritten.
