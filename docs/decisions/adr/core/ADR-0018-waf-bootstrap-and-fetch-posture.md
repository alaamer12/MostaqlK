# ADR-0018 — Session-Gated Fetch Posture: Bounded WAF Bootstrap, Android Mint Ships Unverified-but-Declared

| Field          | Value                                                                               |
| -------------- | ----------------------------------------------------------------------------------- |
| Status         | Accepted                                                                            |
| Date           | 2026-12-11                                                                          |
| Deciders       | Owner delegated the call ("do the best choices, I trust you", close-topics session) |
| Technical area | Sources, HTTP boundary, platform mints (v4 R1.10 / D53 / §11 item 8)                |
| Supersedes     | —                                                                                   |
| Superseded by  | —                                                                                   |
| Version        | 1.0.4.dev122                                                                        |

## Question the work asked

Two related open items from the v4 record: (a) §9.2 item 7 / R1.10 — the
Android half of the AWS WAF
token bootstrap was recorded as unwired (`UnavailableTokenMint`), while Windows
was proven; (b) §11
item 8 — the owner's standing call on ToS posture. On inspection, (b) was
already ruled: **D54**
(2026-11-05, owner's ruling) ships the bootstrap ON BY DEFAULT with a
per-source kill switch,
single-flight + refresh counters through `InteractionLogger`, and
token-as-secret handling — all
implemented in `MostaqlWafTokenProvider`/`MostaqlFetcher`. §11 item 8 was stale
text. What genuinely
remained open was only the Android half and a confirmation that the implemented
envelope matches the
ruling.

## Context

`AndroidWebViewTokenMint` is **already implemented and registered**
(`MauiProgram.cs` `#elif ANDROID`)
— a real `WebView` + `CookieManager` mint of ~200 lines that reports
`IsAvailable` as the factual
"device has a WebView provider" and explicitly declares itself unproven
on-device. The v4 record's
"unwired" note predates the file landing. Failure already degrades honestly: no
token → `waf_challenge`
error kind → the profile read reports unavailable instead of fabricating data.

The WAF bootstrap itself is measured, not speculative: headless Chromium and
the shipped WebView2
mint both pass Mostaql's `/u/` challenge anonymously (200 / ~76–95 KB replay),
`navigator.webdriver`
hiding is required, and the reference log shows `http_429=20` against
`html_ok=162` — the rate
limiter, not the token, is the binding constraint.

## Options considered

- **Hold Android behind `UnavailableTokenMint` until device-verified.**
  Rejected as the *permanent*
  posture: it strands Android profile reads indefinitely on a verification step
  that needs hardware
  nobody has scheduled, while the code path already fails honestly. Kept as the
  *interim* truth —
  which is what the file already declares.
- **Ship the Android mint unverified with no declaration.** Rejected: an
  unmarked guess is exactly
  the failure class this project keeps correcting.
- **Ship it declared-unverified, inside explicit guardrails.** Chosen.
- **Refuse the pattern entirely on ToS grounds.** Rejected: the pattern reads
  pages the site serves
  to any browser anonymously, at human-scale rates, with the site's own
  challenge mechanism; the
  owner's tooling already operates it and the product's differentiator depends
  on it. What would
  change the answer is evidence of circumvention beyond the documented
  bootstrap — credential
  stuffing, auth-wall bypass, or rate evasion — none of which exists.

## Decision

1. **ToS posture — confirmed, not reopened:** D54 already rules the bootstrap
   ships on-by-default
   under the documented bounds (kill switch, single-flight, counters, secret
   handling — all present
   in code). This ADR restates the envelope for the record: GET-only on
   anonymously served public
   pages, the existing rate limiter and cadence govern all requests, token
   refresh is reactive on
   challenge (never proactive hammering), and a failed mint degrades to an
   honest "unavailable"
   state rather than retries or circumvention. Nafezly needs none of this
   (plain HTTP, no
   challenge). Any expansion beyond that envelope — authenticated surfaces,
   session-cookie use at
   scale, proxy rotation — is a new decision.
2. **Android mint:** ships as implemented, registered, and **declared
   unverified-on-device** —
   `IsAvailable` reports the factual provider check only, and the class doc
   says what is unproven.
   First real Android device run is the verification event; until then Android
   profile reads may
   fail with `waf_challenge`, which is the designed honest outcome, not a bug.
3. **Windows stays the reference implementation** — it is the only mint with
   measured challenge
   passes, and the ParserTests honesty checks pin that claim.

## Consequences

- No code change is required by this ADR; it converts two "open" notes into
  standing rulings.
- If a future capture shows Mostaql hardening the challenge (e.g., requiring
  interaction, or
  fingerprinting beyond `navigator.webdriver`), the mint fails closed —
  `waf_challenge` — and this
  ADR is revisited rather than silently worked around.
- The ToS ruling is deliberately narrow: it covers the documented bootstrap on
  public pages. Any
  expansion (session-cookie use at scale, authenticated surfaces, proxy
  rotation) is a new decision,
  not covered here.

## Reversal boundary

Reverting the ToS posture means unregistering `ITokenMint` implementations and
letting Mostaql
profile reads report unavailable everywhere — a one-line DI change per platform
plus the read path
degenerating honestly. Reverting the Android ruling means nothing mechanically
(the file already
exists); it would only strip the "unproven" declaration, which is never the
right direction.
