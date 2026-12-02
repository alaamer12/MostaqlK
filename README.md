# MostaqlK

Multi-platform freelance project monitor, offline archive, academy web portal, and scraper/admin platform for `mostaql.com` and `nafezly.com`.

---

## Repository Structure

```text
MostaqlK/
├── apps/
│   ├── maui/          # .NET MAUI desktop & mobile app (Windows, Android, iOS, MacCatalyst)
│   ├── web/           # Astro SSR website + bundled PocketBase runtime (apps/web/pocketbase/)
│   └── admin/         # Blazor Admin dashboard + shared MostaqlK.Engine + Docker/Railway config
├── docs/              # Architecture docs, ADRs, postmortems, UNITS.md, and DocFX config (docs/docfx/)
├── tools/             # Cross-app quality gate (tools/quality-gate.ps1)
├── .config/           # Local .NET tool manifest (dotnet-tools.json)
└── start.ps1          # Universal launcher from the repository root
```

### App Guides

- **[apps/maui/README.md](apps/maui/README.md)** — Native `.NET MAUI` desktop & mobile client
- **[apps/web/README.md](apps/web/README.md)** — Astro SSR website & PocketBase backend
- **[apps/admin/README.md](apps/admin/README.md)** — Blazor Admin portal & shared `MostaqlK.Engine`

---

## Universal Launcher (`start.ps1`)

Run any subsystem directly from the repository root:

```powershell
.\start.ps1 web      # Start Astro web dev server (apps/web)
.\start.ps1 db       # Start PocketBase server (apps/web/pocketbase)
.\start.ps1 desktop  # Start MAUI desktop app (apps/maui)
.\start.ps1 admin    # Start Blazor Admin app (apps/admin)
.\start.ps1 gate     # Run quick .NET quality gate (tools/quality-gate.ps1 -Quick)
```

---

## Quality & Verification

Run the unified .NET quality gate from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quality-gate.ps1 -Quick
```

Options:
- `-Build` — Also builds Windows Canary and Stable MAUI targets
- `-AdminE2E` — Runs published Admin Playwright E2E tests
- `-Android` — Builds the Android MAUI target
- `-FormatChanged` / full format check — Enforces `.editorconfig` code style
