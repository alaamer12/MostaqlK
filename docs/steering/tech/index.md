# Tech Tier Index

> Engineering stack, structure, runtime mechanisms, doctrines, and operational
> playbooks partitioned by surface.
> Business vision and domain rules live in
> [`../perception/index.md`](../perception/index.md).

| Surface                           | Index                                  | Primary Focus                                                                                        |
| --------------------------------- | -------------------------------------- | ---------------------------------------------------------------------------------------------------- |
| **Shared Core (`.NET 11`)**       | [`shared/index.md`](shared/index.md)   | 5-tier `.csproj` structure, pipeline & diff engine, concurrency/rate-limiter, backend-UI contract    |
| **Desktop (`Windows MAUI`)**      | [`desktop/index.md`](desktop/index.md) | WinUI chrome, Watchdog/WER minidumps, bundle extraction pin (portable deprecated), WebView2 WAF mint |
| **Mobile (`Android / iOS MAUI`)** | [`mobile/index.md`](mobile/index.md)   | Touch navigation, ADB launch flags, frame-aligned SSIM visual parity, Android handlers               |
| **Admin (`Blazor + DuckDB`)**     | [`admin/index.md`](admin/index.md)     | Admin ingestion/DuckDB/Hangfire stack and Railway container deployment runbook                       |
| **Web (`Astro + PocketBase`)**    | [`web/index.md`](web/index.md)         | Astro SSR + Bun + PocketBase stack, TypeScript 7 verification, and production deployment             |
