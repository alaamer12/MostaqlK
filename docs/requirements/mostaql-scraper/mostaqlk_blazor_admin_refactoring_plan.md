# MostaqlK Refactoring Plan: Extracting `MostaqlK.Engine` & Adding a Blazor Admin Dashboard

## 1. Objective & Architectural Strategy

The goal of this refactoring is to add a **web-only Admin Dashboard built with Blazor (Interactive Server)** while keeping the existing **.NET 10 MAUI Desktop application (`MostaqlK`)** intact—without rewriting the desktop XAML UI or breaking Windows packaging.

### Key Architectural Decisions
* **No `.Web.cs` files inside MAUI's `UI/` folder:** MAUI's multi-targeting (`*.Windows.cs`, `*.Android.cs`) shares a single XAML visual tree. Blazor uses ASP.NET Core (`Microsoft.NET.Sdk.Web`) and HTML/CSS/Razor (`.razor`), so it must live in its own dedicated project.
* **Share the Engine, not the UI:** Extract all platform-agnostic business logic (Scraper, 3-stage HTML Parsers, SQLite + FTS5 Repositories, Diff Engine, Rate Limiter, Worker Pool, and Domain Models) into a pure `net10.0` Class Library (`MostaqlK.Engine`).
* **Blazor Interactive Server (No Extra REST API Needed):** Running Blazor Server in the same process as `MostaqlK.Engine` lets `.razor` pages inject `IProjectRepository`, `IPollService`, and `GlobalAppStatusService` directly, with live pipeline updates pushed over SignalR.
* **Dual Entry Points for Build & Deployment:** Separate `MostaqlK.Web.sln` and a targeted `Dockerfile` ensure Linux cloud hosts (**Railway** and **Render**) build only `Engine + Admin` and never touch the MAUI/Windows project.

---

## 2. Repository Structure: Before vs. After

### Before (Current Single-Project Layout)
```text
MostaqlK/
├── MostaqlK.csproj               # Single MAUI project (Windows/Android/iOS/Mac + Engine)
├── MauiProgram.cs
├── App.xaml / App.xaml.cs
├── Core/                         # Mostly pure C#, ~3 files coupled to MAUI
├── Models/                       # 100% pure C#
├── Infrastructure/               # Database, Http/Parsers, Windows Toasts, Security
├── Services/                     # Pipeline (pure C#), CrashReporter, CloseBehavior
├── Features/                     # MAUI XAML Pages & ViewModels
├── UI/                           # MAUI DesignSystem, PipelineRadar, TrayIcon
├── Platforms/                    # Windows Watchdog, Splash, Tray, Mobile scaffolds
├── Resources/                    # Fonts, SVGs, Onboarding PNGs (~8.7 MB)
├── MostaqlK.UITests/
├── scripts/
├── tools/
└── docs/
```

### After (Target Multi-Project Solution)
```text
MostaqlK/
├── MostaqlK.sln                  # [NEW] Full local dev solution (Engine + Desktop + Admin + Tests)
├── MostaqlK.Web.sln              # [NEW] Linux/Cloud solution (Engine + Admin ONLY — no MAUI)
├── Dockerfile                    # [NEW] Multi-stage Linux build for Railway / Render
├── .dockerignore                 # [NEW] Excludes Desktop, UITests, docs, large PNG assets
├── railway.toml                  # [NEW] Optional Railway deployment config
├── render.yaml                   # [NEW] Optional Render Blueprint config
│
├── src/
│   ├── MostaqlK.Engine/          # [NEW] Pure net10.0 Class Library (Zero MAUI references)
│   │   ├── MostaqlK.Engine.csproj
│   │   ├── DependencyInjection.cs        # [NEW] Shared AddMostaqlkEngine() registration
│   │   ├── Core/                         # [MOVED] Result, DomainError, Formatting, Policies
│   │   │   └── Abstractions/             # [NEW] ISettingsStore, ISecretProtector, IAppDirectoryProvider
│   │   ├── Models/                       # [MOVED] 100% unchanged
│   │   ├── Infrastructure/
│   │   │   ├── Database/                 # [MOVED] SqliteConnectionFactory, Repositories, FTS5
│   │   │   └── Http/                     # [MOVED] MostaqlScraper, CookieJar, Parsers, AssetDownloadService
│   │   └── Services/
│   │       ├── Pipeline/                 # [MOVED] PollService, WorkerPool, DiffEngine, TokenBucketRateLimiter
│   │       ├── GlobalAppStatusService.cs # [MOVED]
│   │       ├── NotificationGrouper.cs    # [MOVED]
│   │       ├── NotificationDispatcher.cs # [MOVED]
│   │       └── INotificationSender.cs    # [MOVED]
│   │
│   ├── MostaqlK.Desktop/         # [MOVED] Existing MAUI app (references MostaqlK.Engine)
│   │   ├── MostaqlK.Desktop.csproj
│   │   ├── MauiProgram.cs                # Calls AddMostaqlkEngine() + Desktop adapters
│   │   ├── Adapters/                     # [NEW] DesktopSettingsStore, DesktopDirectoryProvider
│   │   ├── Features/                     # [UNCHANGED]
│   │   ├── UI/                           # [UNCHANGED]
│   │   ├── Platforms/                    # [UNCHANGED]
│   │   ├── Infrastructure/
│   │   │   ├── Notifications/            # [KEPT] WindowsToastSender, WinAppSdk/WinRt variations
│   │   │   └── Security/                 # [KEPT] Windows DPAPI & Mobile SecretProtector
│   │   └── Resources/                    # [UNCHANGED]
│   │
│   └── MostaqlK.Admin/           # [NEW] Blazor Web App (net10.0, Interactive Server)
│       ├── MostaqlK.Admin.csproj         # References MostaqlK.Engine ONLY
│       ├── Program.cs                    # Web entry point, DI, Auth, $PORT binding
│       ├── appsettings.json
│       ├── Components/                   # All Blazor Frontend UI lives here
│       │   ├── App.razor
│       │   ├── Routes.razor
│       │   ├── Layout/                   # MainLayout.razor, AdminSidebar.razor
│       │   ├── Pages/                    # Dashboard.razor, Projects.razor, ProjectDetails.razor, Settings.razor
│       │   └── Shared/                   # ProjectCard.razor, PipelineStatusBar.razor, ConfirmModal.razor
│       ├── Services/                     # Web-specific host adapters
│       │   ├── PipelineBackgroundHost.cs # IHostedService managing PollService + WorkerPool
│       │   ├── WebAppDirectoryProvider.cs# Resolves MOSTAQLK_DATA_DIR (/data)
│       │   ├── JsonSettingsStore.cs      # File/SQLite-backed ISettingsStore
│       │   ├── WebSecretProtector.cs     # ASP.NET Core DataProtection (Linux-safe)
│       │   └── WebNotificationSender.cs  # Broadcasts notifications to Web UI
│       └── wwwroot/                      # CSS (Tailwind/MudBlazor), Tajawal fonts, SVGs
│
├── tests/
│   └── MostaqlK.UITests/         # [MOVED] Updated project reference
├── scripts/                      # Update paths to src/MostaqlK.Desktop/
├── tools/                        # Update paths in ErrorHandlingAudit & ParserTests
└── docs/
```

---

## 3. Step-by-Step Refactoring Plan

### Phase 1: Create `MostaqlK.Engine` & Decouple MAUI

1. **Create the solutions and Engine project:**
   ```bash
   dotnet new sln -n MostaqlK
   dotnet new sln -n MostaqlK.Web
   dotnet new classlib -n MostaqlK.Engine -o src/MostaqlK.Engine -f net10.0
   ```
2. **Add Engine NuGet packages** to `src/MostaqlK.Engine/MostaqlK.Engine.csproj`:
   * `HtmlAgilityPack` (`1.12.4`)
   * `Microsoft.Data.Sqlite` (`10.0.10`)
   * `SQLitePCLRaw.bundle_e_sqlite3` (`3.0.5`)
   * `Microsoft.Extensions.DependencyInjection.Abstractions`
   * `Microsoft.Extensions.Logging.Abstractions`
   * *(Do **not** include `Microsoft.Maui.*` or `System.Security.Cryptography.ProtectedData` in Engine.)*
3. **Move pure code into `MostaqlK.Engine`:**
   * `Models/*` (zero changes required)
   * `Infrastructure/Database/*` (zero changes required — `SqliteConnectionFactory` already accepts `dbPath`)
   * `Infrastructure/Http/*` (Scraper, Parsers, `CookieJar`, `AssetDownloadService`)
   * `Services/Pipeline/*` (`PollService`, `WorkerPool`, `DiffEngine`, `TokenBucketRateLimiter`, `DiscoveryQueue`, `EnrichmentWorker`, `InFlightTracker`, `SqliteCommittedProvider`, `InFlightSetProvider`)
   * `Services/GlobalAppStatusService.cs`, `Services/CookieStore.cs`, `Services/NotificationGrouper.cs`, `Services/NotificationDispatcher.cs`, `Services/INotificationSender.cs`
   * `Core/*` **except** `Core/Navigation/AppRoutes.cs` and `Core/Platform/FilePreferences.cs` (keep those in Desktop).
4. **Introduce 3 thin abstractions** in `MostaqlK.Engine/Core/Abstractions/` to remove the remaining MAUI dependencies:
   * **`ISettingsStore`**: Replaces direct calls to `Preferences.Default` / `FilePreferences` inside `PollService`, `TokenBucketRateLimiter`, and `WorkerPool`:
     ```csharp
     public interface ISettingsStore
     {
         T Get<T>(string key, T defaultValue);
         void Set<T>(string key, T value);
     }
     ```
   * **`ISecretProtector`**: Abstracts encryption used by `CookieStore` / `SecretRepository` so Desktop keeps Windows DPAPI while Admin uses Linux-safe ASP.NET Core Data Protection:
     ```csharp
     public interface ISecretProtector
     {
         byte[] Protect(byte[] plaintext);
         byte[] Unprotect(byte[] ciphertext);
     }
     ```
   * **`IAppDirectoryProvider`** *(already exists in `AppPaths.cs`)*: Move the interface to `MostaqlK.Engine` and remove the fallback reference to `Microsoft.Maui.Storage.FileSystem`.
5. **Create `DependencyInjection.cs`** in `MostaqlK.Engine`:
   Extract the shared service registrations from `MauiProgram.cs` (the Chrome-impersonating `HttpClient`, `SqliteConnectionFactory`, repositories, parsers, `MostaqlScraper`, `DiffEngine`, `TokenBucketRateLimiter`, `WorkerPool`, `PollService`, `NotificationDispatcher`) into a single extension method:
   ```csharp
   public static class EngineServiceCollectionExtensions
   {
       public static IServiceCollection AddMostaqlkEngine(
           this IServiceCollection services,
           string databasePath)
       {
           // Register HttpClient (with Chrome headers), SQLite, Repositories,
           // Parsers, Scraper, Pipeline, and NotificationDispatcher.
           return services;
       }
   }
   ```

---

### Phase 2: Reconnect `MostaqlK.Desktop` (Zero-Regression Gate)

1. Move the existing MAUI project files into `src/MostaqlK.Desktop/` and rename `MostaqlK.csproj` to `MostaqlK.Desktop.csproj` (keep `<AssemblyName>MostaqlK</AssemblyName>` so binaries, mutexes, and tray registrations remain identical).
2. Add `<ProjectReference Include="..\MostaqlK.Engine\MostaqlK.Engine.csproj" />`.
3. Implement thin Desktop adapters in `src/MostaqlK.Desktop/Adapters/`:
   * `DesktopSettingsStore : ISettingsStore` (wraps existing `FilePreferences`).
   * `WindowsSecretProtector : ISecretProtector` (wraps existing `SecretProtector`).
4. Update `MauiProgram.cs` to call `builder.Services.AddMostaqlkEngine(AppPaths.DatabasePath)` alongside the existing Windows/MAUI registrations (`WindowsToastSender`, `TrayIconService`, Sentry, ViewModels, Pages).
5. Update project paths in:
   * `.github/workflows/build-and-release.yml`
   * `scripts/` (release and build scripts)
   * `tools/ParserTests/` and `tools/ErrorHandlingAudit/`
   * `tests/MostaqlK.UITests/`
6. **Verification Gate:** Build and launch `MostaqlK.Desktop` on Windows and run `tools/ParserTests` and `tools/ErrorHandlingAudit` to confirm zero regressions before starting Blazor.

---

### Phase 3: Scaffold `MostaqlK.Admin` (Blazor Interactive Server)

1. **Create the Blazor Web App:**
   ```bash
   dotnet new blazor -n MostaqlK.Admin -o src/MostaqlK.Admin -f net10.0 --interactivity Server
   dotnet sln MostaqlK.sln add src/MostaqlK.Engine src/MostaqlK.Desktop src/MostaqlK.Admin
   dotnet sln MostaqlK.Web.sln add src/MostaqlK.Engine src/MostaqlK.Admin
   dotnet add src/MostaqlK.Admin reference src/MostaqlK.Engine
   ```
2. **Implement Web Host Adapters** in `src/MostaqlK.Admin/Services/`:
   * **`PipelineBackgroundHost : BackgroundService`**: Starts `WorkerPool` and `PollService` when the web server boots and shuts them down cleanly on `SIGTERM` (critical for Railway/Render zero-downtime redeploys).
   * **`WebAppDirectoryProvider : IAppDirectoryProvider`**: Reads `MOSTAQLK_DATA_DIR` environment variable (defaulting to `./data` locally and `/data` in Docker).
   * **`JsonSettingsStore : ISettingsStore`**: Stores scraper settings (`settings_max_requests_per_minute`, `settings_safe_requests`, etc.) in `{DataDir}/settings.json` with thread-safe locking.
   * **`WebSecretProtector : ISecretProtector`**: Uses `IDataProtectionProvider` with keys persisted to `{DataDir}/keys` so encrypted Mostaql cookies survive container restarts on Linux.
   * **`WebNotificationSender : INotificationSender`**: Stores recent notifications in memory/SQLite and fires a C# event that subscribed Blazor components listen to for live toast alerts.
3. **Wire up `src/MostaqlK.Admin/Program.cs`:**
   ```csharp
   var builder = WebApplication.CreateBuilder(args);

   var dataDir = Environment.GetEnvironmentVariable("MOSTAQLK_DATA_DIR")
       ?? Path.Combine(builder.Environment.ContentRootPath, "data");
   Directory.CreateDirectory(dataDir);

   // Persist DataProtection keys on the mounted volume (Linux-safe cookie encryption)
   builder.Services.AddDataProtection()
       .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));

   builder.Services.AddRazorComponents()
       .AddInteractiveServerComponents();

   // Engine + Web Adapters
   builder.Services.AddSingleton<IAppDirectoryProvider>(new WebAppDirectoryProvider(dataDir));
   builder.Services.AddSingleton<ISettingsStore, JsonSettingsStore>();
   builder.Services.AddSingleton<ISecretProtector, WebSecretProtector>();
   builder.Services.AddSingleton<INotificationSender, WebNotificationSender>();
   builder.Services.AddMostaqlkEngine(Path.Combine(dataDir, "mostaqlk.db"));

   // Start Scraper Pipeline with the Web Host
   builder.Services.AddHostedService<PipelineBackgroundHost>();

   // Health check endpoint for Railway / Render
   builder.Services.AddHealthChecks();

   var app = builder.Build();
   app.MapHealthChecks("/health");
   app.MapStaticAssets();
   app.MapRazorComponents<App>()
      .AddInteractiveServerRenderMode();

   app.Run();
   ```
4. **Build the Admin UI in `src/MostaqlK.Admin/Components/`:**
   * Copy `Tajawal-*.ttf` fonts and SVG icons from `Resources/` to `src/MostaqlK.Admin/wwwroot/`.
   * Reuse the existing HTML mockups in `.repertoire/design/mvp/` as direct templates for `.razor` components (`Dashboard.razor`, `Projects.razor`, `ProjectDetails.razor`, `Settings.razor`).
   * Subscribe to `PollService.StatusChanged` and `GlobalAppStatusService` events inside `.razor` pages using `InvokeAsync(StateHasChanged)` and unsubscribe in `Dispose()`.
   * **Security:** Add ASP.NET Core Cookie Authentication (e.g., admin password configured via environment variable `ADMIN_PASSWORD_HASH`) before exposing the dashboard publicly.

---

## 4. Deployment Entry Points (Docker, Railway & Render)

### Option A: Docker (Recommended for .NET 10 on Railway & Render)

Both Railway and Render automatically detect a root `Dockerfile`. Using a multi-stage build ensures the Linux container **never sees `MostaqlK.Desktop`**.

**`Dockerfile` (in repository root):**
```dockerfile
# Stage 1: Build ONLY Engine + Admin
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/MostaqlK.Engine/MostaqlK.Engine.csproj src/MostaqlK.Engine/
COPY src/MostaqlK.Admin/MostaqlK.Admin.csproj src/MostaqlK.Admin/
RUN dotnet restore src/MostaqlK.Admin/MostaqlK.Admin.csproj

COPY src/MostaqlK.Engine/ src/MostaqlK.Engine/
COPY src/MostaqlK.Admin/ src/MostaqlK.Admin/
RUN dotnet publish src/MostaqlK.Admin/MostaqlK.Admin.csproj \
    -c Release -o /app/publish --no-restore

# Stage 2: Minimal Linux ASP.NET Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV MOSTAQLK_DATA_DIR=/data
ENV ASPNETCORE_ENVIRONMENT=Production
RUN mkdir -p /data

EXPOSE 8080
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} dotnet MostaqlK.Admin.dll"]
```

**`.dockerignore` (in repository root):**
```text
src/MostaqlK.Desktop/
tests/
tools/
docs/
scripts/
.repertoire/
.junie/
.github/
**/bin/
**/obj/
```

### Option B: Native Build (Without Docker)

If you prefer native builds on Render or Railway, point the build command explicitly to `MostaqlK.Admin.csproj` (or `MostaqlK.Web.sln`) so the host ignores `MostaqlK.sln`:

* **Render (`render.yaml`):**
  ```yaml
  services:
    - type: web
      name: mostaqlk-admin
      runtime: docker # or dotnet if .NET 10 native is available
      healthCheckPath: /health
      disk:
        name: mostaqlk-data
        mountPath: /data
        sizeGB: 1
      envVars:
        - key: MOSTAQLK_DATA_DIR
          value: /data
  ```
* **Railway (`railway.toml`):**
  ```toml
  [build]
  builder = "DOCKERFILE"
  dockerfilePath = "Dockerfile"

  [deploy]
  healthcheckPath = "/health"
  restartPolicyType = "ON_FAILURE"
  ```

---

## 5. Cloud Production Checklist (Railway & Render)

| Concern | Requirement | Why It Matters |
| :--- | :--- | :--- |
| **Persistent Volume** | Mount a Volume / Disk at `/data` | Container filesystems are ephemeral; without a mounted volume, `mostaqlk.db`, downloaded attachments, and `settings.json` reset on every deploy. |
| **Data Protection Keys** | Persist keys to `/data/keys` | Linux does not have Windows DPAPI (`ProtectedData`). Persisting ASP.NET Core keys prevents Mostaql session cookies from becoming unreadable after restarts. |
| **Dynamic `$PORT` Binding** | Listen on `http://0.0.0.0:${PORT:-8080}` | Both Railway and Render inject `PORT` dynamically and route external HTTPS traffic to it. |
| **Single Scraper Instance** | Keep replica count = `1` | SQLite WAL mode supports concurrent reads, but running multiple scraper replicas against one SQLite file causes write lock contention and duplicate scraping requests. |
| **Graceful Shutdown** | Implement `StopAsync` in `PipelineBackgroundHost` | Ensures in-flight enrichment workers finish committing to SQLite before the container terminates during redeploy. |
| **Admin Auth** | Protect routes with `[Authorize]` | Prevents unauthorized users from modifying rate limits, viewing session cookies, or pausing the scraper. |

---

## 6. Final Verification Gates

- [ ] `dotnet build MostaqlK.Web.sln -c Release` succeeds cleanly on **Linux** (or inside Docker) with zero MAUI workloads installed.
- [ ] `dotnet build src/MostaqlK.Desktop/MostaqlK.Desktop.csproj -f net10.0-windows10.0.19041.0` succeeds on **Windows** and passes existing smoke/UI tests.
- [ ] `docker build -t mostaqlk-admin .` builds quickly (ignoring Desktop assets) and serves the dashboard on `http://localhost:8080` with `/health` returning `200 OK`.
- [ ] Stopping and restarting the container with `-v mostaqlk_data:/data` preserves scraped projects, settings, and encrypted cookies.