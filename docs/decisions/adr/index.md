# Architectural Decision Records (ADRs)

> Unified ADR router organized by owning surface to prevent ID collisions
> across independent tracks (`ADR-0017`..`ADR-0019` exist independently in
> `core/` and `admin/`).

| Surface                                | Index                              | Range                                                                |
| -------------------------------------- | ---------------------------------- | -------------------------------------------------------------------- |
| **Core / Shared `.NET 10`**            | [`core/index.md`](core/index.md)   | `ADR-0001`, `ADR-0002`, `ADR-0004`–`ADR-0007`, `ADR-0016`–`ADR-0019` |
| **MAUI Client (`Desktop` & `Mobile`)** | [`maui/index.md`](maui/index.md)   | `ADR-0020`                                                           |
| **Admin Workbench (`apps/admin`)**     | [`admin/index.md`](admin/index.md) | `ADR-0003`, `ADR-0008`–`ADR-0015`, `ADR-0017`–`ADR-0019`             |
| **Web & Academy (`apps/web`)**         | [`web/index.md`](web/index.md)     | `0001`–`0005`                                                        |
