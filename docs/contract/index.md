# MostaqlK Contracts

This collection documents responsibility ownership across MostaqlK's explicit
architectural layers. Every cross-layer responsibility has exactly one
contract: either single-layer ownership (`OoU`) or an all-layer shared protocol
(`AoU`).

## Layers

- **0 — Storage:** Client and admin SQLite databases, triggers, FTS indexes,
  preference files, DuckDB archives, and PocketBase storage.
- **1 — Pure Domain & Capabilities:** Zero-I/O canonical types, normalization
  rules, business profiles, capability manifests, adaptive lexicons, and
  feature-flag definitions.
- **2 — Runtime & Site Sources:** Stateful HTTP and WAF fetching, site parsing
  modules, persistence repositories, background pipelines, authority bus
  dispatch, and diagnostics logging.
- **3 — App Hosts:** Desktop and Mobile native UI shells, Blazor Admin
  workbench, Astro SSR web templates, OS integrations, and composition roots.

## Documents

- [Access Decision Vessel](access_decision_vessel.md) — routes gated feature
  access through ordered authority souls (ops flag, security, host, source
  capability, entitlement, quota) into typed verdicts with remediation.
- [Adaptive Domain Terminology](adaptive_domain_terminology.md) — resolves
  single-source native terms versus multi-source neutral terms by active scope.
- [Animation Safety](animation_safety.md) — guards UI frame ticks, composition
  handles, and reduced-motion pausing inside client hosts.
- [Authority Bus Mutations](authority_bus_mutations.md) — defines the shared
  intra-app signal protocol decoupling static UI actions from active background
  workers.
- [Blank Value Normalization](blank_value_normalization.md) — defines blank
  text trimming, null collapse, and the missing-scalar display placeholder.
- [Budget Band Classification](budget_band_classification.md) — parses
  multi-script money ranges and maps midpoints into discrete localized budget
  bands.
- [Canonical Project URL Shape](canonical_project_url_shape.md) — enforces
  canonical slugged project addresses across validation, scrape recovery, and
  database triggers.
- [Canonical Value Normalization](canonical_value_normalization.md) —
  normalizes monetary, quantity, and duration inputs with inference-first drift
  recovery and single-field fault isolation.
- [Capability Parity Orchestration](capability_parity_orchestration.md) —
  models hierarchical per-source capabilities and evaluates full, partial, or
  unavailable cross-site coverage.
- [Channel Identity Isolation](channel_identity_isolation.md) — derives all
  channel-isolated OS identifiers and storage roots from a single compiled
  identity switch.
- [Enriched Feed Keyset Authority](enriched_feed_keyset_authority.md) — owns
  `api_enriched_feed` membership, monotonic `seq` ordering, and the
  single-transaction enrichment-commit append.
- [Enum Deserialization Strictness](enum_deserialization_strictness.md) —
  separates fail-safe enum parsing on untrusted inputs from fail-fast
  validation on configuration settings.
- [Feature Flag Gating](feature_flag_gating.md) — governs runtime feature
  toggles, override precedence, and non-destructive disable semantics.
- [Field Drift Telemetry Logging](field_drift_telemetry_logging.md) — streams
  bounded per-field schema-drift telemetry separately from interactive
  diagnostic logs.
- [HTTP Failure Classification](http_failure_classification.md) — classifies
  HTTP failures into the closed `TransportSignalKind` ladder signal set and
  computes symmetric backoff jitter.
- [Identifier Key Normalization](identifier_key_normalization.md) — enforces
  locale-invariant key folding, universal script digit conversion, and
  composite cross-source entity keys.
- [Language Pack Resolution](language_pack_resolution.md) — resolves immutable
  BCP-47 fallback chains, lexical numeric rules, and localized vocabularies
  without embedded strings.
- [Medallion Bronze/Silver Projection](medallion_bronze_silver_projection.md)
  — owns source-native Bronze 3NF schemas, the polymorphic Silver projection
  contract, atomic commits, offline re-projection, and anti-poisoning rules.
- [Opaque Page Token Cursors](opaque_page_token_cursors.md) — mints and
  validates AES-GCM page-token cursors bound to feed position and filter digest.
- [Platform API Consumer Credentials](platform_api_consumer_credentials.md) —
  owns consumer key issuance, scoped verification, and dual-key rotation for
  Platform API v1.
- [Platform API Error Envelope](platform_api_error_envelope.md) — projects
  every `/api/*` failure into the RFC 9457 problem envelope with the
  `API-001`..`API-015` code vocabulary.
- [Platform API Filter Grammar](platform_api_filter_grammar.md) — binds the
  hermetic filter DSL allowlist to storage indexes while the host owns parsing
  and violation reporting.
- [Platform API Idempotency Ledger](platform_api_idempotency_ledger.md) —
  claims, replays, and expires `Idempotency-Key` requests for mutating Platform
  API calls.
- [Relational Write Arbitration](relational_write_arbitration.md) — serializes
  multi-step relational writes, explicit conflict policies, and write-once
  project semantics.
- [Schema Migration Ordering](schema_migration_ordering.md) — orders composable
  SQLite schema modules topologically with checksum tracking and strict
  foreign-key verification.
- [Schema Version File Isolation](schema_version_file_isolation.md) — isolates
  client SQLite files per schema version so older binaries cannot corrupt newer
  channel databases.
- [Scraped Detail Coercion](scraped_detail_coercion.md) — coerces and validates
  scraped scalar detail attributes cleanly on both ingest and storage read
  paths.
- [Scoped Configuration Bounds](scoped_configuration_bounds.md) — intersects
  six ordered bound layers (System→Source→Surface→Channel×Env→Plan→User)
  into effective values with exact clamping provenance.
- [Secret and Session Protection](secret_and_session_protection.md) — seals
  session cookies and credentials at rest per platform and forbids secret
  emission in diagnostics.
- [Settings Catalog Authority](settings_catalog_authority.md) — owns setting
  definitions, scope routing between shared system and per-platform bands, and
  safe cadence floors.
- [Settings Container Persistence](settings_container_persistence.md) —
  persists scoped settings containers atomically with deferred batch writes and
  dirty state tracking.
- [Source Module Isolation](source_module_isolation.md) — isolates external
  site URLs, selectors, cookies, capabilities, and ID bands behind
  platform-blind host seams.
- [Staged Flow Control](staged_flow_control.md) — governs cross-tributary
  admission, dual-loop adaptive pacing, credit backpressure, non-blocking
  deferral, and the unified 4-stage SEDA execution kernel across all hosts.
- [Typed Domain Primitives](typed_domain_primitives.md) — requires validated
  primitives, brands, and shapes across domain boundaries with raw values
  converted once at system edges.
- [UTC Timestamp Representation](utc_timestamp_representation.md) — enforces
  invariant UTC ISO-8601 storage and transport with safe read parsing across
  all layers.
