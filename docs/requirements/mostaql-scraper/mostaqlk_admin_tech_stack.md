# MostaqlK Admin — Final Tech Stack Specification

> **Target Platform:** **.NET 10** (`net10.0`) — **Blazor Web App (Interactive Server)** deployed via Docker on Linux, with Railway as the primary validated host. Portable configuration may target compatible hosts, but Render validation is not required.
>
> **Reconciliation (2026-11-27):** The owner selected Hangfire and pinned `DuckDB.NET.Data.Full` to `2.0.1-preview.1`. The active architecture decisions are under `docs/adr/`.

---

## 1. Core Application & UI Layer

| Category | Technology / Package | Role in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Web Framework** | **ASP.NET Core Blazor (Interactive Server)** | Single-process web dashboard with live SignalR updates directly connected to `MostaqlK.Engine`. |
| **UI Component Library** | **`MudBlazor`** | Application shell (Collapsible Sidebar, Topbar, DataGrids, Forms, Dialogs) styled via `MudTheme` (Calm Sea palette). |
| **Data Visualization** | **`Blazor-ApexCharts`** (v8.x) | All 11 analytical pages: 24×7 Heatmaps, Bubble/Scatter Matrices, Survival/Velocity Curves, BoxPlots, and Funnels. |
| **Icons** | **`Blazicons.Lucide`** | Clean, uniform `2px`-stroke SVG icons matching the wireframe scaffold. |
| **Browser State** | **`ProtectedLocalStorage`** *(Built-in)* | Persists encrypted UI preferences (sidebar collapsed state, active timezone, filters) per browser. |

---

## 2. Authentication & Security

| Category | Technology / Package | Role in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Authentication** | **ASP.NET Core Identity** | Full built-in authentication, password hashing (`PBKDF2`), login/logout flows, and future multi-admin / OAuth extensibility. |
| **Data Protection** | **ASP.NET Core DataProtection** *(Built-in)* | Linux-safe encryption for Mostaql session cookies and Identity cookies (keys persisted to `/data/keys`). |

---

## 3. Data Storage, ORM & Analytics Engine

| Category | Technology / Package | Role in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Identity DB & ORM** | **EF Core 10 SQLite** (`Microsoft.EntityFrameworkCore.Sqlite`) | Owns only ASP.NET Core Identity tables and migrations in `/data/identity.db`. |
| **Operational DB** | **Microsoft.Data.Sqlite + Dapper** | Owns `admin_live.db` with explicit `PRAGMA user_version` migrations, transactions, ingestion, leases, and audit rows. |
| **High-Speed Query Mapping** | **`Dapper`** | Lightweight mapping for operational and analytical SQL queries and bulk ingestion reads/writes. |
| **Analytical Engine** | **DuckDB 2.0.1-preview.1** (`DuckDB.NET.Data.Full`) | Rebuildable OLAP projection for medians, quantiles, `VARIANT` parser telemetry, timezone heatmaps, and Parquet querying. The preview package is pinned and must pass native Linux/storage/extension tests before release. |
| **Long-Term Archive** | **Apache Parquet (ZSTD)** | Compressed historical snapshots and telemetry stored in `/data/archive/*.parquet`. |

---

## 4. Background Jobs & Caching

| Category | Technology / Package | Role in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Cron & Job Scheduling** | **`Hangfire`** (`Hangfire.AspNetCore` + SQLite Storage) | Schedules recurring jobs (`ParquetArchiveJob`, database checkpoints, anomaly/rollup passes) with a built-in monitoring dashboard. |
| **Smart Caching** | **`ZiggyCreatures.FusionCache`** | High-performance caching for DuckDB analytical queries with Eager Refresh (`staleWhileRevalidate`), Fail-Safe, and Stampede Protection. |

> **Operational Tip for Hangfire + SQLite:** Point Hangfire to its own dedicated SQLite file (e.g., `/data/hangfire.db`) instead of sharing `/data/admin_live.db`. This prevents Hangfire's polling heartbeats from contending with the scraper's write lock (`SQLITE_BUSY`).

---

## 5. Developer Experience, Formatting, Testing & Export

| Category | Technology / Package | Role in `MostaqlK.Admin` |
| :--- | :--- | :--- |
| **Human-Readable Formatting** | **`Humanizer`** + **`Humanizer.Core.ar`** | Relative timestamps (`"3 hours ago"` / `"منذ 3 ساعات"`), duration formatting (`Time-to-Hire`), and storage byte sizes. |
| **Timezone Conversion** | **`TimeZoneInfo`** *(Built-in .NET 10)* + **`TimeZoneConverter`** | Cross-platform IANA/Windows timezone mapping for `Africa/Cairo` and `Asia/Riyadh` reporting. |
| **Data Export** | **`CsvHelper`** | Clean CSV export for analytical tables (Skills Matrix, Sniper Queue, Client Cohorts). |
| **Test Data** | **`Bogus`** | Generates synthetic projects, bids, and snapshots only inside automated tests and an explicitly labeled development harness; never seeds production tables. |

---

## 6. Reference `MostaqlK.Admin.csproj` Package List

```xml
<ItemGroup>
  <!-- UI, Charts & Icons -->
  <PackageReference Include="MudBlazor" Version="*" />
  <PackageReference Include="Blazor-ApexCharts" Version="*" />
  <PackageReference Include="Blazicons.Lucide" Version="*" />

  <!-- Auth & EF Core SQLite -->
  <PackageReference Include="Microsoft.AspNetCore.Identity.EntityFrameworkCore" Version="10.0.*" />
  <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="10.0.*" />
  <PackageReference Include="Microsoft.EntityFrameworkCore.Tools" Version="10.0.*" PrivateAssets="all" />

  <!-- Operational SQL & Analytics -->
  <PackageReference Include="Dapper" Version="*" />
  <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.*" />
  <PackageReference Include="DuckDB.NET.Data.Full" Version="2.0.1-preview.1" />

  <!-- Background Jobs & Caching -->
  <PackageReference Include="Hangfire.AspNetCore" Version="*" />
  <PackageReference Include="Hangfire.Storage.SQLite" Version="*" />
  <PackageReference Include="ZiggyCreatures.FusionCache" Version="*" />

  <!-- Formatting, Timezones & Export -->
  <PackageReference Include="Humanizer" Version="*" />
  <PackageReference Include="Humanizer.Core.ar" Version="*" />
  <PackageReference Include="TimeZoneConverter" Version="*" />
  <PackageReference Include="CsvHelper" Version="*" />
  <!-- Bogus belongs in test projects, not the production Admin project. -->
</ItemGroup>
```

---

## 7. Quick Production Reminders (Railway primary)

1. **Reverse Proxy Headers:** Call `app.UseForwardedHeaders(...)` in `Program.cs` so ASP.NET Core Identity cookies work over HTTPS behind the trusted Railway proxy.
2. **Enum Aliases:** Keep the 5 `MudBlazor` / `ApexCharts` enum aliases in `_Imports.razor` (`Color`, `Align`, `Size`, `LabelPosition`, `Theme`).
3. **Single Replica:** Keep `Replica = 1` on cloud hosting so SQLite WAL writes, DuckDB, and Hangfire jobs run without multi-node lock conflicts.
4. **Separate Hangfire DB:** Store Hangfire tables in `/data/hangfire.db` to keep `/data/admin_live.db` isolated for high-throughput scraping.