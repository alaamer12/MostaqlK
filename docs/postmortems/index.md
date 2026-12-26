# Incident Postmortems Index

> Blameless root-cause investigations and dump-analysis recipes from
> Windows/MAUI runtime incidents.
> Binding animation guardrails derived from these incidents live in
> [`../architecture/ui-architecture.md`](../architecture/ui-architecture.md).

| Postmortem                                                                                                                         | Incident Focus                                                                                                                               |
| ---------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- |
| [`animation-tick-failfast-2026-10-28.md`](animation-tick-failfast-2026-10-28.md)                                                   | WinUI dispatcher-timer stowed exception fail-fast (`0xC000027B`)                                                                             |
| [`published-layout-dispatcher-failfast-2026-10-28.md`](published-layout-dispatcher-failfast-2026-10-28.md)                         | Published layout dispatcher crash + WER minidump parsing recipe (§12)                                                                        |
| [`radar-iterationcount-stow-failfast-2026-10-31.md`](radar-iterationcount-stow-failfast-2026-10-31.md)                             | Swallowed native `KeyFrameAnimation` throw causing off-thread finalizer flood                                                                |
| [`long-idle-background-crash-postmortem.md`](long-idle-background-crash-postmortem.md)                                             | Summary postmortem: long-idle background WinUI crash                                                                                         |
| [`long-idle-background-crash-full-investigation.md`](long-idle-background-crash-full-investigation.md)                             | Full investigation: transform allocations, finalizer thread, and `TransformReuseMapping`                                                     |
| [`onboarding-icon-crash-report.md`](onboarding-icon-crash-report.md)                                                               | Runtime `ImageSource` mutation crash on onboarding icon render                                                                               |
| [`feed-vanishing-project-cards-2026-11-01.md`](feed-vanishing-project-cards-2026-11-01.md)                                         | Feed card vanishing & rank-mutation invariant (`A5` ordering rule)                                                                           |
| [`windows-single-file-portable-postmortem.md`](windows-single-file-portable-postmortem.md)                                         | Portable single-file apphost extraction before managed code (`DOTNET_BUNDLE_EXTRACT_BASE_DIR`) — **mode deprecated**, directory publish only |
| [`windows-single-file-temp-eviction-and-native-crash-handling.md`](windows-single-file-temp-eviction-and-native-crash-handling.md) | `%TEMP%` extraction cleanup eviction & `BundleExtractionGuard` pin — **mode deprecated**, directory publish only                             |
| [`windows-directory-publish-crash-fixes-2026-12.md`](windows-directory-publish-crash-fixes-2026-12.md)                             | Directory publish crash trio: WAS 1.8 regression, forwarder loop, stale `AppWindow`, and sv{N} DB isolation                                  |
