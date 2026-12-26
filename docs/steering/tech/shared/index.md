# Shared Tech Index

> Technical specifications for the shared `.NET 11` assemblies (`packages/`,
> `capabilities/`, `runtime/`, `sources/`).

| Document                                                     | Scope                                                                                                                                |
| ------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------ |
| [`repo-layout.md`](repo-layout.md)                           | Active 5-tier repository tree, tier rules, and host entry points                                                                     |
| [`pipeline-and-concurrency.md`](pipeline-and-concurrency.md) | Two-tier pipeline, `DiffEngine`, `InFlightTracker`, `DiscoveryQueue`, `WorkerPool`, `TokenBucketRateLimiter`                         |
| [`backend-ui-contract.md`](backend-ui-contract.md)           | Live backend-to-UI contracts (`ISourceDescriptor`, `BrandTokenSet`, `PlatformEnablement`, `FilterFacets`, `ISourcePageContribution`) |
| [`resilience-and-retry.md`](resilience-and-retry.md)         | Poll/enrichment failure isolation, schema-sanity checks, backoff ceilings, and `EnrichmentStatus.Failed` handling                    |
