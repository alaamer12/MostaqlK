# Reference & Catalogs Index

> Authoritative code-verified tables, `/typing` and Bugfree catalogs, UI units
> registry, and SQL schemas.

| Document                                                       | Authority Scope                                                                         | Enforced By                                            |
| -------------------------------------------------------------- | --------------------------------------------------------------------------------------- | ------------------------------------------------------ |
| [`configuration-reference.md`](configuration-reference.md)     | `SettingsCatalog.Builtin` mirror (`## Full settings table`) and scope-ownership rulings | `ParserTests.TestConfigurationReferenceMatchesCatalog` |
| [`../TYPES_CATALOG.md`](../TYPES_CATALOG.md)                   | Authoritative `/typing` Tier-1/2/3 registry (`Primitives`, `Brands`, `Shapes`)          | `ParserTests.TypingTiersGate`                          |
| [`sync-blocks.md`](sync-blocks.md)                             | Multi-home invariants synchronized across docs, code, and `ParserTests`                 | `AGENTS.md` §19                                        |
| [`../UNITS.md`](../UNITS.md)                                   | Router for the per-app unit catalogs under [`../units/`](../units/index.md)             | Reviewed per `AGENTS.md` §14                           |
| [`table-reference.md`](table-reference.md)                     | Base SQLite DDL, functional dependencies, and 3NF/BCNF normalization proofs             | `SchemaMigrationRunner` / `DbMigrationTests`           |
| [`dotnet-testing-tools-2026.md`](dotnet-testing-tools-2026.md) | `.NET 11` test runner & coverage tooling reference                                      | —                                                      |
