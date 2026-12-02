# Linux portability review — Blazor Admin → one Railway Linux x64 container

Agent: `linux-portability-reviewer`
Mode: READ-ONLY. No file in the worktree was modified except this report.
Snapshot audited: worktree `D:\.Private\MostaqlK-Canary-Blazor`, branch `feat/blazor-mostaql-scraper`,
HEAD `e5f71ae` ("docs: the feed postmortem's open crash, revised with eight dumps instead of seven")
**with a large uncommitted working tree** (the `Core/ Features/ Infrastructure/ Services/ UI/` → `src/MostaqlK.Engine/`
rename is staged, `src/MostaqlK.Admin/MostaqlK.Admin.csproj` last written Dec 1 12:18, `Dockerfile` Nov 30 16:45,
`MostaqlK.csproj` / `CHANGELOG.md` Nov 30 17:03). Version 1.0.4.dev100 / build 105 per `docs/decisions/states.md:36`.
The shipped graph = `src/MostaqlK.Admin` → `src/MostaqlK.Engine` (364 `.cs/.razor/.json/.css/.csproj` files under `src/`).
The root MAUI tree (`App.xaml.cs`, `MauiProgram.cs`, `Platforms/`, `MostaqlK.csproj`) is **not** in the container and was
only read to confirm it is not referenced (`MostaqlK.Web.slnx`, `Dockerfile:5-6`).
Skill used: `code-review-and-quality` lens + the repo's `treasure-findings`-style orthogonal sweep (no skill file was
modified; commands were read-only `ls`/`cat`/`grep`/`find` and one ELF string probe).

Docker is not installed here (known limitation, not a finding). Every claim below is from reading code, reading a
committed publish artifact, or reading an ELF binary. Sites I could not settle without a Linux runtime are marked
**[NEEDS CI PROOF]** with the exact command.

---

## 1. Raw evidence (each inspected site)

### 1.1 Build / deploy surface

`Dockerfile` (40 lines, quoted with line numbers):
```
1  FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
4  COPY MostaqlK.Web.slnx .
5  COPY src/MostaqlK.Engine/MostaqlK.Engine.csproj src/MostaqlK.Engine/
6  COPY src/MostaqlK.Admin/MostaqlK.Admin.csproj src/MostaqlK.Admin/
7  RUN dotnet restore src/MostaqlK.Admin/MostaqlK.Admin.csproj
9  COPY src/ src/
10 RUN dotnet publish src/MostaqlK.Admin/MostaqlK.Admin.csproj \
11     -c Release --no-restore -r linux-x64 --self-contained false -o /app /p:UseAppHost=false
18 FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
19 WORKDIR /app
20 COPY --from=build /app ./
24 ENV RAILWAY_RUN_UID=1000
25 RUN mkdir -p /data && chown -R app:app /data
26 USER app
27 ENV ASPNETCORE_ENVIRONMENT=Production \
28     ASPNETCORE_URLS=http://0.0.0.0:8080 \
29     PORT=8080 \
30     DOTNET_RUNNING_IN_CONTAINER=true \
31     DOTNET_gcServer=0 \
32     DOTNET_GCConserveMemory=9 \
33     DOTNET_GCHeapHardLimit=0xA000000 \
34     MALLOC_ARENA_MAX=2 ...
38 VOLUME ["/data"]
40 ENTRYPOINT ["dotnet", "MostaqlK.Admin.dll"]
```
There is no `TZ`, no `LANG`, no `LD_LIBRARY_PATH`, no `HEALTHCHECK`, no `dotnet publish` of anything else.
There is no `Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `global.json`,
or `nuget.config` anywhere in the repo (verified with `ls` at root and under `src/`), so the Dockerfile's minimal
`COPY` set omits no build input. Consequence: the container SDK is whatever `sdk:10.0` carries; the local SDK is
`10.0.404` per `.repertoire/agents/railway-deploy-readiness-auditor.md` §2.

`railway.json:1-16` — `healthcheckPath: /health/ready`, `healthcheckTimeout: 300` (number),
`drainingSeconds: "30"` (**string**), `restartPolicyType: ON_FAILURE`, `numReplicas: 1`.

`src/MostaqlK.Engine/MostaqlK.Engine.csproj:25-30`:
```xml
<ItemGroup Condition="'$(Channel)' != 'canary'">
    <Compile Remove="Core\Platform\ChannelIdentity.Canary.cs" />
</ItemGroup>
<ItemGroup Condition="'$(Channel)' == 'canary'">
    <Compile Remove="Core\Platform\ChannelIdentity.Stable.cs" />
</ItemGroup>
```
Those are the **only two backslashes in any path in the whole shipped graph's MSBuild inputs**
(`grep -n 'Compile Include=|Compile Remove=|Content Include=|None Include=|EmbeddedResource' ` over all
`src/*/*.csproj`, `tests/*/*.csproj`, `tools/*/*.csproj`). `ChannelIdentity.Stable.cs:8` and
`ChannelIdentity.Canary.cs:8` both declare `public const string Suffix`, and `:11`/`:11` both declare
`public static readonly bool IsCanary` — a partial-class duplicate member is CS0102/CS0108.

`.github/workflows/build-and-release.yml:17-39` — job `build-linux-container` runs on `ubuntu-latest` and does
`docker build --progress=plain -t mostaqlk-admin:ci . 2>&1 | tee linux-container-build.log` (`:26`) plus
`docker image inspect` (`:29`), uploaded as artifact `MostaqlK-Linux-Container-Build`. No job **runs** the container.

### 1.2 Natives — do the `.so` files actually ship?

`src/MostaqlK.Admin/MostaqlK.Admin.csproj:12-27` — `DuckDB.NET.Data.Full 2.0.1-preview.1`,
`Microsoft.EntityFrameworkCore.Sqlite 10.0.15`, `SQLitePCLRaw.bundle_e_sqlite3 3.0.5`,
`SQLitePCLRaw.lib.e_sqlite3 3.50.3`, `Hangfire.Storage.SQLite 0.4.3`, `MudBlazor 9.14.0`.

Committed Linux publish evidence (no publish was run for this review):
```
.repertoire/progress/admin-linux-publish-final/        (Nov 29 20:48)
.repertoire/progress/admin-linux-publish-dev98/        (Nov 30 05:18)
.repertoire/progress/admin-linux-publish-dev97/        (Nov 30 04:31)
```
`ls` of `admin-linux-publish-final/`: `libduckdb.so` (96,530,664 B) and `libe_sqlite3.so` (1,470,824 B) **at the
publish root**, no `runtimes/` directory, plus `MostaqlK.Admin.dll`, `MostaqlK.Engine.dll`, `MudBlazor.dll`,
`SQLite-net.dll`, `SQLitePCLRaw.batteries_v2.dll`, `TimeZoneConverter.dll`, `ZiggyCreatures.FusionCache.dll`,
`wwwroot/`, and per-culture satellite dirs (`ar/ ca/ de/ es/ fa/ fr/ nb/ nl/ pt pt-BR pt-PT/ ru/ sv/ tr-TR/ zh/ zh-TW/`).
Same two `.so` files appear flattened in the local `src/MostaqlK.Admin/bin/Release/net10.0/linux-x64/` output
(`runtimes/linux-x64/native/{libduckdb.so,libe_sqlite3.so}` also exist in the RID-neutral `bin/Release/net10.0/`).

`MostaqlK.Admin.deps.json` (published, linux-x64) contains the strings `libduckdb.so` and `libe_sqlite3.so`
as native assets → the host resolves them from the app directory.

`MostaqlK.Admin.runtimeconfig.json` (published):
```json
"configProperties": { "MVVMTOOLKIT_ENABLE_INOTIFYPROPERTYCHANGING_SUPPORT": true,
  "System.GC.Server": true, ... }
```
— i.e. the Web SDK's default Server-GC is baked into the artifact that `Dockerfile:31` tries to turn off by env.

ELF probe of the shipped `libduckdb.so` (read-only `grep -a` over the committed artifact):
```
needed sonames found : libc.so.6  libdl.so.2  libgcc_s.so.1  libm.so.6  libpthread.so.0  libstdc++.so.6
not found            : libgomp.so.1  libatomic.so.1  librt.so.1
symbol versions      : up to GLIBCXX_3.4.22 , up to GLIBC_2.25
libe_sqlite3.so       : libc.so.6 only
```
So DuckDB's only non-default dependency is **`libstdc++.so.6`** (GCC 6+, trivially satisfied by Debian
bookworm/trixie *if the package is installed*). Whether `mcr.microsoft.com/dotnet/aspnet:10.0` installs
`libstdc++6` (directly or transitively via `libicu`) could not be established from this machine — my fetches of the
dotnet-docker Debian Dockerfiles 404'd. **[NEEDS CI PROOF]**

### 1.3 Paths and the filesystem

- `grep` for backslashes inside string literals across `src/**/*.{cs,razor}`: **no path literals at all.** The only
  hits are `NafezlyJsonLd.cs:130-136` (JSON escapes), `ToastBranding.cs:52,55` (regex), and
  `ChannelIdentity.cs:32-35` + `WatchdogPolicy.cs:38` (`@"Local\…"` named-kernel-object prefixes).
  `ChannelIdentity.SingletonMutexName/WakeEventName/WatchdogMutexName` and `WatchdogPolicy.CleanExitEventName`
  are referenced **only** from the root MAUI tree — `grep` in `src/MostaqlK.Admin` for `ChannelIdentity`,
  `new Mutex`, `EventWaitHandle`, `PosixSignal`, `Environment.FailFast` → **zero hits**.
- No `DllImport`, `LibraryImport`, `NativeLibrary`, `RuntimeInformation`, `OperatingSystem.`, `IsOSPlatform`,
  `SupportedOSPlatform`, `Environment.SpecialFolder`, `AppContext.BaseDirectory`, `X509*`, `Microsoft.Win32`,
  `Registry`, `EventLog`, `PerformanceCounter`, `FileSystemWatcher`, `Process.Start`, `taskkill`, `curl`,
  `powershell` anywhere under `src/`. The only `#if` directives in the shipped graph are `DEBUG`
  (`FeedTrace.cs:47-51`, `SqliteConnectionFactory.cs:24/53/67/74`, `CookieJar.cs:86-90/110-143`).
- `HttpErrorTypeMapping`-style `SocketsHttpHandler` only: `HttpClientPolicyFactory.cs:56`.

`src/MostaqlK.Admin/Configuration/AdminOptions.cs:9,19-33`:
```csharp
public string DataRoot { get; set; } = "/data";
public string LiveDatabasePath => Path.Combine(DataRoot, "admin_live.db");   // + identity/hangfire/analytics/
                                                                              // archive/keys/settings/attachments
...
if (!Path.IsPathFullyQualified(DataRoot))
    throw new InvalidOperationException("Admin:DataRoot must be an absolute path.");
```
`src/MostaqlK.Admin/appsettings.json:3` — `"DataRoot": "/data"` (shipped in the image).
`src/MostaqlK.Admin/Program.cs:51-59,61-76,92,95-96,117-127,133-134`:
```csharp
builder.Host.ConfigureHostOptions(configure => configure.ShutdownTimeout = TimeSpan.FromSeconds(15));
InteractionLogger.LogFilePathResolver = () => Path.Combine(options.DataRoot, "log", "interaction-log.txt");
foreach (var directory in new[] { options.DataRoot, options.ArchiveDirectory, options.KeysDirectory,
    Path.GetDirectoryName(options.LiveDatabasePath)!, …, options.AttachmentsDirectory })
    Directory.CreateDirectory(directory);
builder.Services.AddSingleton(new SqliteConnectionFactory(options.LiveDatabasePath, ensureSchema: false));
var settingsRepository = new JsonSettingsRepository(options.SettingsPath);
… new AnalyticsOperationLog(options.DataRoot) … new AnalyticsResourceProbe(options.DataRoot)
var port = builder.Configuration.GetValue("PORT", 8080);
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
```
Note `log/` is **not** in that created set; `InteractionLogger.cs:214-218` and `AnalyticsOperationLog.cs:32-33`
create it lazily, and `DuckDbAnalyticsProjection.cs:117-118` / `ExportService.cs:87,205` create
`/data/tmp/analytics` and `/data/tmp/exports`. Nothing writes next to the executable; `WORKDIR /app` is read-only
in effect.

Path-comparison sites (the brief's item 1):
- `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:163-172` — **correct on both platforms**:
  ```csharp
  var rootPrefix = destinationDirectory.EndsWith(Path.DirectorySeparatorChar) ? … ;
  var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
  if (!Path.GetFullPath(localPath).StartsWith(rootPrefix, comparison)) …
  ```
  `:260-264` `SanitizeFileName` uses `Path.GetInvalidFileNameChars()` **plus** explicit `'/'` and `'\\'`, and
  `:276-279` renames Windows device names (`CON/PRN/AUX`) even on Linux.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs:13,17-21` —
  `ConcurrentDictionary<string, byte> Active = new(StringComparer.OrdinalIgnoreCase)` keyed by `Path.GetFullPath(path)`.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.cs:1388` — `if (!file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)`.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs:848-862` — `IsSafeArchiveFileName` uses
  `StringComparison.Ordinal` throughout and requires lowercase hex → matches `Guid.ToString("N")`.
- `src/MostaqlK.Engine/Core/Diagnostics/BundleExtractPolicy.cs:26-38,94-111` — `Path.DirectorySeparatorChar` +
  `Path.AltDirectorySeparatorChar` handled correctly, but this is desktop bundle-cache code with no Admin caller.

Atomic-write sites (all `temp-in-same-directory` + `File.Move`, which is `rename(2)` on Linux, same filesystem):
- `src/MostaqlK.Admin/Persistence/JsonSettingsRepository.cs:137-164` — `FileMode.CreateNew` + `FileOptions.WriteThrough`
  + `stream.Flush(flushToDisk: true)` + `File.Move(tempPath, _filePath, overwrite: true)`, `TryDelete` in `finally`;
  payload from `JsonSerializer.SerializeToUtf8Bytes` (UTF-8, **no BOM**), keys compared with `StringComparer.Ordinal`
  (`:39,68,97`); read path `File.ReadAllText` (`:103`) with BOM detection.
- `src/MostaqlK.Admin/Analytics/DuckDbAnalyticsProjection.Archive.cs:356,386,392-405` (parquet partition temp +
  `File.Move` without overwrite, guarded by `File.Exists`), `:802-821` (`WriteManifestAtomicAsync`, same pattern).
- `src/MostaqlK.Engine/Infrastructure/Http/AssetDownloadService.cs:177,183,219,227`.
- `src/MostaqlK.Engine/Services/Diagnostics/InteractionLogger.cs:249-265` (`File.Move(source, destination, overwrite: true)`
  rolling rotation), `:220` `File.AppendAllText(logFilePath, line, Encoding.UTF8)` (**BOM at creation**), `:194`
  `entry.Append(Environment.NewLine)`, `:169` `DateTimeOffset.Now.ToString("O")`.
- No `File.Replace`, no `File.SetAttributes`/`FileAttributes` use, no `CreateSymbolicLink`, no `FileStream` with
  `FileOptions.DeleteOnClose`, no FILE_FLAG_BACKUP semantics anywhere in `src/`.

### 1.4 /proc, /sys, process and resources

`src/MostaqlK.Admin/Infrastructure/Memory/CgroupMemoryReader.cs` (full file, 73 lines):
```csharp
 42  var maxPath = "/sys/fs/cgroup/memory.max";
 43  var currentPath = "/sys/fs/cgroup/memory.current";
 44  if (!File.Exists(maxPath) || !File.Exists(currentPath)) return false;
 49  var maxText = File.ReadAllText(maxPath).Trim();
 50  if (maxText == "max" || !long.TryParse(maxText, out limit) || limit <= 0) return false;
 55  return long.TryParse(File.ReadAllText(currentPath).Trim(), out usage);
 …
 62  var limitPath = "/sys/fs/cgroup/memory/memory.limit_in_bytes";   // v1
 69  return long.TryParse(File.ReadAllText(limitPath).Trim(), out limit)
 70      && limit > 0                                                   // no "unlimited" sentinel check
 …
 32  var fallback = Math.Max(256L * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
 33  var workingSet = Environment.WorkingSet;
 16  var usage = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > 0 ? Math.Min(Environment.WorkingSet, override) : 0;
  5  public long RecommendedDuckDbBytes => Math.Clamp(LimitBytes / 4, 64L*1024*1024, 256L*1024*1024);
```
`src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs:17-56,64-111`:
```csharp
 26  var path = NearestExistingDirectory(dataRoot);
 27  var drive = new DriveInfo(path);
 31      total = drive.TotalSize;  free = drive.AvailableFreeSpace;
 38  var memoryLimit = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
 39  using var process = Process.GetCurrentProcess();
 40  var current = Math.Min(process.WorkingSet64, memoryLimit);
 41  var memoryRatio = memoryLimit > 0 ? (double)current / memoryLimit : 0;
 44      memoryRatio >= 0.88, diskRatio <= 0.10, memoryRatio >= 0.75);
 93  var memory = _memoryReader.Read();
 95  var ratio = memory.LimitBytes > 0 ? Math.Clamp((double)memory.UsageBytes / memory.LimitBytes, 0, 1) : 0;
 98  return snapshot with { MemoryCurrentBytes = memory.UsageBytes, MemoryLimitBytes = memory.LimitBytes, … };
```
`src/MostaqlK.Admin/Infrastructure/Memory/MemoryGovernor.cs:5-8` — soft 0.75 / recover 0.70 / hard 0.88 / recover 0.80.
Consumers of the flags: `Ingestion/IngestionProcessor.cs:67` (`governor?.Snapshot().HardPressure` → skip work),
`Services/ExportService.cs:145-156` (503 on hard memory pressure, 503 on disk pressure),
`Analytics/DuckDbAnalyticsProjection.cs:375,426-435` (run outcome `memory_pressure`/`disk_pressure`),
`Analytics/DuckDbAnalyticsProjection.Archive.cs:104-105`, `Analytics/DashboardPageReader.cs:669-679`.
`src/MostaqlK.Admin/Analytics/AnalyticsLimits.cs:20-22` — `DuckDbMemoryLimit = "128MB"`, `DuckDbThreads = 2`,
`DuckDbTempLimit = "256MB"`; applied at `DuckDbAnalyticsProjection.cs:505-517` together with
`TempDirectory = Path.Combine(options.DataRoot, "tmp", "analytics")` (`:117`),
`EnableExternalAccess = true`, `AutoloadKnownExtensions = false`, `AutoinstallKnownExtensions = false`,
`AllowUnsignedExtensions = false`. No DuckDB extension download, no `$HOME`/`~/.duckdb` dependency.
`CgroupMemoryReader.RecommendedDuckDbBytes` is dead in the Admin graph (never called — `grep` finds only its definition).

Lifecycle: `Program.cs:51` `HostOptions.ShutdownTimeout = 15 s`; `Program.cs:213-219` Hangfire
`WorkerCount`, `Queues = ["pipeline","analytics","maintenance"]`, `ServerTimeout = 1 min`,
`ShutdownTimeout = 15 s`; `Program.cs:261` `projection.EnsureFreshAsync(…, app.Lifetime.ApplicationStopping)`;
`Program.cs:264` `throw new InvalidOperationException("Admin analytics projection could not be initialized.", …)`.
`Program.cs:232-246` awaits `AdminDatabaseMigrator.InstallAsync` before readiness, then
`SourceReadiness.Initialize(...)`; `Program.cs:267` `WaitAsync`.
`Ingestion/IngestionBackgroundService.cs:47-64`:
```csharp
public override async Task StopAsync(CancellationToken cancellationToken) {
    … _stopping?.Cancel();
    var completed = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(15), cancellationToken));
    if (completed != all) logger.LogWarning("Ingestion shutdown reached the 15-second checkpoint; …");
    await base.StopAsync(cancellationToken); }
```
`Services/PipelineCoordinator.cs:152` `public Task StopAsync(…) => Task.CompletedTask;` and
`:769-781 PipelineCoordinatorHostingStartup : IHostingStartup` (`grep -rn "IHostingStartup"` — the only one; no
`[assembly: HostingStartup]` and no `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES` anywhere in the repo).
No `PosixSignalRegistration`, no `Console.CancelKeyPress`, no `AppDomain.CurrentDomain.ProcessExit` in `src/`.
`Health/AdminDatabaseHealthCheck.cs:36-38,90-100,117-120` — readiness is false once `ApplicationStopping` is set;
the write probe is
```csharp
 90  using var writeProbe = new FileStream(store.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize: 1);
 97  catch (UnauthorizedAccessException ex) { return HealthCheckResult.Unhealthy($"The {store.Name} SQLite store is read-only.", ex); }
```
`Hangfire/HangfireStorageFactory.cs:10-17` — `SQLiteOpenFlags.ReadWrite | Create | FullMutex`,
`storeDateTimeAsTicks: true`, `BusyTimeout = 10 s`; `:44` `AcquireDistributedLock → NoopLock.Instance`.
`Hangfire/JobRegistry.cs:36` `TimeZone = TimeZoneInfo.Utc`, `:20` `"* * * * *"`, `:62-74` fixed crons —
no Windows timezone id anywhere (`grep TimeZoneInfo|TZConvert|FindSystemTimeZoneById` over `src/` returns only
`JobRegistry.cs:36`); `TimeZoneConverter.dll` ships only as a Hangfire dependency.

### 1.5 Locale, time, encoding, Arabic text

`grep` for `DateTime.Now|DateTime.Today|ToLocalTime|TimeZoneInfo` over `src/` — the desktop-only hits are
`CrashCauseDigest.cs:200-204` (`crashLocalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)`) and the
`@"Local\…"` names. The **Admin** hits are exactly three:
```
Components/AdminQueryStatus.razor:11   <time datetime="@Envelope.AsOfUtc.ToString("O")">@Envelope.AsOfUtc.ToLocalTime().ToString("g")</time>
Components/TelemetryControls.razor:65  @(_status.LastSuccessUtc?.ToLocalTime().ToString("g") ?? "Not recorded")
Components/TelemetryControls.razor:82  @(source.LastScanUtc?.ToLocalTime().ToString("g") ?? "Not recorded")
```
Culture-dependent formatting without `CultureInfo.InvariantCulture` (same grep, filtered):
```
Components/AdminQueryStatus.razor:10   @Envelope.SampleCount.ToString("N0")
Components/TelemetryControls.razor:64  @_status.RequestsPerMinute.ToString("F1")
Components/TelemetryControls.razor:81  @source.RequestsPerMinute.ToString("F1")
Components/AdminChartDataTable.razor:25        @(point?.Value?.ToString("0.##") ?? "—")
Components/AdminChartPanel.razor:332,370,393   …ToString("0.##")
Components/StorageHealth.razor:80              $"Health and disk check passed at {DateTimeOffset.UtcNow:g} UTC."
Components/StorageHealth.razor:99,126          $"{new FileInfo(path).Length:N0} bytes" / $"{size:N0} bytes"
Components/AdminFilterBar.razor:52             value?.UtcDateTime.ToString("yyyy-MM-dd")
Analytics/ExportQueryCatalog.cs:153            $"mostaqlk-{page}-{safeSource}-{nowUtc:yyyyMMdd-HHmmss}.{extension}"
Ingestion/AdminIngestionStore.cs:952           $"{kind}:manual:{source ?? "all"}:{now:yyyyMMddHHmm}:{Guid.NewGuid():N}"
Jobs/PipelineJobs.cs:18,29                     $"pipeline:recurring:{DateTimeOffset.UtcNow:yyyyMMddHHmm}:{source ?? "all"}"
```
Contrast the deliberately invariant neighbours, which prove the convention is known:
`AdminChartPanel.razor:317,318,360-362,361,389` all pass `CultureInfo.InvariantCulture` for `style="…"` numbers;
`DashboardPageReader.cs:689` `AnalyticsLimits.DuckDbThreads.ToString(CultureInfo.InvariantCulture)`;
`AnalyticsModels.cs:18` `dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)`;
`DuckDbAnalyticsProjection.Archive.cs:145` `from.ToString("yyyy_MM", CultureInfo.InvariantCulture)`;
`ExportService.cs:395-400` invariant for every `FormatValue` branch; `LoginThrottle.cs:125`, `SourceId.cs:22,33`,
`CookieParser.cs:129-130`, `ProjectionFactMapper.cs:204-205`, `AdminIngestionStore.cs:595,1715,1767`,
`AnalyticsScope.cs:205,268,334,353,410,430,436` all use `*InvariantCulture`/`InvariantCultureIgnoreCase`;
`grep 'ToLower()|ToUpper()'` → **zero** culture-less case folds in `src/`.
`DashboardEndpoints.cs:257` `long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)`;
`ExportService.cs:340-349` `CsvWriterOptions { Separator = ',', NewLine = "\r\n", Injection = CsvEscape }`
→ CSV bytes are platform-independent by construction.
`Analytics/AnalyticsOperationLog.cs:35-38`:
```csharp
var json = JsonSerializer.Serialize(record, JsonSerializerOptions.Default);
lock (_writeLock) { File.AppendAllText(_path, json + Environment.NewLine); }   // \r\n on Windows, \n on Linux
```
`grep` for `.jsonl`/`interaction-log` consumers: only producers (`AnalyticsOperationLog.cs:25`,
`Program.cs:59`) and the desktop postmortems' `grep`s; no byte-for-byte consumer in `src/` or `tools/`.
The Admin never sets `InvariantGlobalization` (unlike `tools/DbMigrationTests.csproj:11`, which does), so it relies
on ICU being present in `aspnet:10.0`.

### 1.6 Case-sensitive static assets

On-disk (case preserved, from `ls`/`find`): `wwwroot/admin-interop.js`, `wwwroot/css/app.css`,
`wwwroot/fonts/{ibm-plex-sans-arabic,jetbrains-mono,plus-jakarta-sans}-*` (all lowercase, `-OFL.txt` uppercase),
`App.razor`, `Routes.razor`, `_Imports.razor`, `Components/AdminRoutes.razor`, `Pages/*.razor`.

References:
```
App.razor:10        <link rel="stylesheet" href="css/app.css" />
App.razor:28        <script src="_content/MudBlazor/MudBlazor.min.js"></script>
App.razor:29        <script src="_framework/blazor.web.js"></script>
Components/AdminRoutes.razor:6   <script src="admin-interop.js"></script>
wwwroot/css/app.css:1-9  url("../fonts/plus-jakarta-sans-500.ttf") … url("../fonts/ibm-plex-sans-arabic-700.ttf")
App.razor:36-37     Navigation.ToAbsoluteUri(Navigation.Uri).AbsolutePath.Equals("/admin/account/login", StringComparison.OrdinalIgnoreCase)
```
Every one of those names matches the on-disk name exactly. Cross-checked against the generated manifest:
```
bin/Release/net10.0/linux-x64/MostaqlK.Admin.staticwebassets.endpoints.json  ("ManifestType":"Build", 202 KB)
  "Route":"css/app.css"  "Route":"admin-interop.js"  "Route":"_content/MudBlazor/MudBlazor.min.js"
  "Route":"fonts/ibm-plex-sans-arabic-OFL.txt"  "Route":"fonts/plus-jakarta-sans-800.ttf"  … (all lowercase, matches disk)
```
and against the published artifact
`.repertoire/progress/admin-linux-publish-final/wwwroot/` →
`css/app.css`, `admin-interop.js`, `fonts/*`, `_framework/blazor.web.js`,
`_content/{Blazicons,Blazor-ApexCharts,MudBlazor}/…`, with `_content/MudBlazor/MudBlazor.min.{js,css}` present.
`Program.cs:47-50` gates `builder.WebHost.UseStaticWebAssets()` to Development only — correct for a published
image, since publish materializes `wwwroot/`.
No `.razor`/`.cs`/`.json`/`.css` file is referenced from code by a case-mismatched string; Blazor components resolve
through types, not filenames, and `grep` finds no `DynamicComponent`/`Type.GetType`/`Assembly.GetType` in the Admin.

### 1.7 Migration `.sql` copies vs the in-code constants

`src/MostaqlK.Engine/Infrastructure/Database/Migrations/` holds `0001…0007.sql`; `SqliteConnectionFactory.cs:14-17`
declares `CurrentSchemaVersion = 7` and the executable constants at `:246` (`Migration0002Sql`), `:262` (`0003`),
`:283` (`0004`), `:292` (`0005`), `:300` (`0006`), `:314` (`0007`), `:350` (`InitialSchemaSql`).
Statement-by-statement comparison, ignoring line endings and comment headers:

| step | `.sql` file | in-code constant | agree? |
|---|---|---|---|
| 0002 | 6 statements | `Migration0002Sql` | identical, same order |
| 0003 | index + rebuild + rename | `Migration0003Sql` | identical (indentation inside the `CREATE TABLE` differs — cosmetic) |
| 0004 | `ALTER TABLE projects ADD COLUMN executor_name TEXT;` | `:283` | identical |
| 0005 | `ALTER TABLE projects ADD COLUMN client_meta TEXT;` | `:292` | identical |
| 0006 | 3 `ALTER TABLE discovery_backlog ADD COLUMN …` | `:300` | identical |
| 0007 | `DROP INDEX` → `owners_new` (13 cols, `PRIMARY KEY (source_id, owner_id)`) → `INSERT…SELECT` (13 cols) → `DROP` → `RENAME` | `:314` | identical |
| 0001 | historical v1 bootstrap (`owner_id INTEGER PRIMARY KEY`, `discovery_backlog.project_id INTEGER PRIMARY KEY`) | `InitialSchemaSql` (already merged to v7: composite owners, `(source_id, project_id)` backlog PK, `executor_name`, `client_meta`, `status/last_error_*`) | **intentionally different**, and the file's own header says so: *"historical reference … No longer executed on fresh installs"* |

**No real divergence.** And the `.sql` files are never read at runtime or embedded:
`grep -n "\.sql|ReadAllText" src/**/*.cs` finds only doc-comment mentions, no `<Content>`/`<EmbeddedResource>` for
them in any csproj, and `tools/DbMigrationTests/Program.cs` contains no `.sql`/`ReadAllText`/`NormalizeLineEndings`
reference. So git `autocrlf` cannot change container behaviour through them.
`0007_owners_composite_key.sql`'s note *"keep the two byte-identical"* is honoured in content but is a doc claim with
no automated gate — nothing in `src/`, `tests/` or `tools/` compares them.
`src/MostaqlK.Engine/Infrastructure/Database/SearchIndex/FtsSchema.sql` exists on disk but is referenced only by a
comment at `FtsQueryService.cs:10`; no code reads it.
`.gitattributes` pins `.githooks/* text eol=lf` and `*.sh text eol=lf` with `* text=auto` otherwise;
`find` shows the only `.sh` files in the repo are Playwright's under `tests/MostaqlK.E2E/bin/**` — and
`.dockerignore` excludes `**/bin/`, `**/tests/`, `**/docs/`, `**/tools/`, `**/.repertoire/`, `**/scratch/`, `**/.env*`,
so no hook or script enters the build context. Hooks are also committed `-rwxr-xr-x`.

### 1.8 Program-configuration surface the container actually reads

`AdminOptions.cs:53-54`/`Program.cs:53-54` read `ADMIN_EMAIL`/`ADMIN_PASSWORD` (+`AdminBootstrap:*`);
`Program.cs:75` `PORT`; `Program.cs:84-87` `options.TrustedProxyCidrs` → `IPNetwork.Parse`;
`Program.cs:102` `builder.Configuration["Admin:HangfireWorkerCount"] is null`; `Program.cs:137`
`MOSTAQLK_E2E_FIXTURE_PATH`; `CgroupMemoryReader.cs:13` `MOSTAQLK_MEMORY_LIMIT_BYTES`; `:35`
`DOTNET_RUNNING_IN_CONTAINER`; `SqliteConnectionFactory.cs:26` `MOSTAQLK_DB_LATENCY` (DEBUG);
`CookieJar.cs:119,129` `MOSTAQLK_COOKIE_*` (**`#if DEBUG` only** — `:85-90` `DevelopmentFallbacksEnabled`,
`:110-143` env/filesystem/`cookies.txt` fallbacks, `CookieParser.cs:154-167` `FindUpwards` from
`Directory.GetCurrentDirectory()`, all compiled out of the Release container). `FeedTrace.cs:47-51`
`MOSTAQLK_TRACE_FEED` is `== "1"` (Ordinal) in Release.
No `UseRequestLocalization`, no `CultureInfo.DefaultThreadCurrentCulture`, no `Thread.CurrentThread.CurrentCulture`
assignment anywhere in `src/`.

---

## 2. Findings

### CRITICAL — would fail, corrupt, or silently misbehave on Linux

**C1 — The memory governor compares process RSS against the *managed heap* limit, so on Linux it reports permanent
hard pressure (or none at all); that switches off ingestion, exports and the projection.**
`src/MostaqlK.Admin/Analytics/AnalyticsResourceProbe.cs:38-44` computes
`memoryLimit = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` and `current = min(WorkingSet64, memoryLimit)`.
With `Dockerfile:33` `DOTNET_GCHeapHardLimit=0xA000000` (160 MiB), `TotalAvailableMemoryBytes` **is** 160 MiB, while
`WorkingSet64` is whole-process RSS — Blazor Server + ASP.NET + Hangfire + ICU + a 96 MB `libduckdb.so` mapping.
`min(RSS, 160 MiB)/160 MiB` saturates at **1.00** → `MemoryGovernor.cs:18` latches `HardPressure = true`
(≥ 0.88, recovers only below 0.80) and it never clears. The same mismatch drives the cgroup fallbacks:
`CgroupMemoryReader.cs:32` uses `max(256 MiB, TotalAvailableMemoryBytes)` = 256 MiB against `Environment.WorkingSet`
(RSS), and `:16-19` (`MOSTAQLK_MEMORY_LIMIT_BYTES` override) uses `min(WorkingSet, override)`.
Consequences are not cosmetic: `Ingestion/IngestionProcessor.cs:67` refuses work,
`Services/ExportService.cs:145-150` returns `analytics.memory_pressure` → 503 (`Api/DashboardEndpoints.cs:267`),
`Analytics/DuckDbAnalyticsProjection.cs:429-435` records the refresh outcome as `memory_pressure`, and
`Analytics/DashboardPageReader.cs:669-679` shows the operator a memory warning. **On the Windows dev machine
`TotalAvailableMemoryBytes` is physical RAM (tens of GB), so the ratio is ~0.005 and none of these branches ever
fires** — which is exactly why the whole throttle subsystem looks fine locally and misbehaves only in the container.
Two related Linux-only mis-scalings in the same reader:
`CgroupMemoryReader.cs:55` reads cgroup v2 `memory.current`, which **includes reclaimable page cache**; a
SQLite/DuckDB workload on a volume pushes `memory.current` toward `memory.max` while nothing is actually leaking →
false pressure. And `:69-71` (cgroup v1) accepts `memory.limit_in_bytes` verbatim; on an unlimited v1 host that is
the `~9.2e18` sentinel, which passes the `limit > 0` test → ratio ≈ 0 → **no pressure ever detected** → the 512 MB
container gets OOMKilled with no shedding first. Both directions are silent.
Smallest fix: make the governor limit = the container limit (`memory.max`, else `MOSTAQLK_MEMORY_LIMIT_BYTES`,
else `Environment.WorkingSet`-free `GC.GetGCMemoryInfo().HighMemoryLoadThreshold`/configured constant) and the usage
= anonymous memory only (`memory.stat`'s `anon`, falling back to `WorkingSet64`); reject a v1 limit above, say,
1 TiB as "unlimited"; and stop using `TotalAvailableMemoryBytes` as a memory-limit proxy anywhere.

**C2 — `libduckdb.so` needs `libstdc++.so.6`, and nothing in the repo proves `aspnet:10.0` has it; a miss is a
hard crash before any endpoint exists.**
Evidence: the shipped ELF lists `libstdc++.so.6` as a needed soname and requires `GLIBCXX_3.4.22`
(`.repertoire/progress/admin-linux-publish-final/libduckdb.so`; §1.2). `Dockerfile:18` is a bare
`FROM mcr.microsoft.com/dotnet/aspnet:10.0` with no `apt-get install libstdc++6` and no `ldd` assertion.
The failure path is terminal, not graceful: `DuckDbAnalyticsProjection.cs:518-528` `connection.Open()` throws
`TypeInitializationException`/`DuckDB.NET` binding error → surfaces as `projectionStatus.IsError` →
`Program.cs:262-265` `throw new InvalidOperationException("Admin analytics projection could not be initialized.")`
before `app.RunAsync()`, so the container dies with a stack trace, Railway retries it 10× (`railway.json:12`) and the
`/health/ready` gate never turns green. (SQLite is safe: `libe_sqlite3.so` needs only `libc.so.6`.)
Smallest fix: one line in the final stage — `RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 && rm -rf /var/lib/apt/lists/*`
— *or*, if `ldd` proves it is already present, a build-time assertion
`RUN ldd /app/libduckdb.so | grep -q 'not a dynamic\|=>' || (echo missing deps; exit 1)` so the image cannot ship
without it. (Dockerfile edits are the main agent's call; this report only names the fix.)

**C3 — Every displayed timestamp is rendered in the *server's* timezone and the *container's* culture, and the
container has neither Cairo time nor a `LANG`.**
`Components/AdminQueryStatus.razor:11` `@Envelope.AsOfUtc.ToLocalTime().ToString("g")` (the header's
"As of:" line, shown on all 11 pages), `Components/TelemetryControls.razor:65` and `:82` (`LastSuccessUtc`,
`LastScanUtc`), plus `Components/StorageHealth.razor:80` `{DateTimeOffset.UtcNow:g} UTC`. Blazor Server renders
server-side, so `ToLocalTime()` uses the **container** TZ, and `Dockerfile:27-36` sets no `TZ`, so
`TimeZoneInfo.Local` is UTC. On the Windows dev box the same build shows Arabia/Cairo local time. Net effect: a
"Last success" that reads 2–3 hours earlier than the desktop app the operator also uses, with no label and no
hint that it is UTC — a silently wrong value on the one line the operator uses to judge freshness. The `.ToString("g")`
half compounds it: the general date/time pattern comes from `CultureInfo.CurrentCulture`, and with no `LANG`/`LC_ALL`
set the container resolves through ICU (`en_US` at best, invariant at worst) instead of the dev machine's culture,
so the format changes too (`11/30/2026 05:03 PM` vs `MM/dd/yyyy HH:mm`).
Smallest fix: drop `.ToLocalTime()`, format `AsOfUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)`
with a literal "UTC" (the `datetime=` attribute already carries the offset-free `"O"` value), and if local display is
wanted, do it client-side from `AsOfUtc` in `admin-interop.js` via the browser's `Intl`.

**C4 — `src/MostaqlK.Engine/MostaqlK.Engine.csproj:26,29` use backslash item specs, and that only works if MSBuild
on Linux normalizes the separator; if it does not, the container build fails to compile the Engine.**
`Dockerfile:10` publishes the Engine on a Linux build host with no `Channel` property, so
`'$(Channel)' != 'canary'` selects `<Compile Remove="Core\Platform\ChannelIdentity.Canary.cs" />`. The default SDK
`Compile` glob produces item specs with `/` on Linux. If `Remove` compares literally (`Core\Platform\…` vs
`Core/Platform/…`), the canary file is **not** removed and both `ChannelIdentity.Stable.cs:8` and
`ChannelIdentity.Canary.cs:8` declare `Suffix`/`IsCanary` on the same partial class → CS0102 duplicate member → the
`docker build` job fails at step `RUN dotnet publish`, which is the one step that has never run locally (no Docker).
This is a genuine open question, not a proven break: MSBuild is documented in places as normalizing slashes and in
others as leaving them (`dotnet/msbuild#3468`), and the repo has no Linux-side Engine build committed as evidence.
Smallest fix (works either way, one character each): `Core/Platform/ChannelIdentity.Canary.cs` /
`…Stable.cs` — or, better, replace the pair with the `$(Channel)`-driven `Compile Include/Exclude` of files named by
a forward-slash path. **[NEEDS CI PROOF]** — see §4 commands P1.

### REQUIRED — works by luck, or degrades

**R1 — `DOTNET_gcServer=0` (`Dockerfile:31`) is fighting the shipped artifact, which says `"System.GC.Server": true`.**
Verified in `.repertoire/progress/admin-linux-publish-final/MostaqlK.Admin.runtimeconfig.json` (§1.2) — the Web SDK
emits Server GC unless `<ServerGarbageCollection>false</ServerGarbageCollection>` is set, and neither
`src/MostaqlK.Admin/MostaqlK.Admin.csproj:1-27` nor any props file sets it. The runtime honour order
(env var → runtimeconfig) means `DOTNET_gcServer=0` *should* win, and ADR-0011:36 and
`docs/deployment/railway.md` both state Server GC is off as fact. If the order is ever the other way, Server GC in a
512 MB container with `GCHeapHardLimit` is an instant OOMKill. Smallest fix: state the intent in the artifact the
same way — add `<ServerGarbageCollection>false</ServerGarbageCollection>` to the Admin csproj (or
`configProperties: {"System.GC.Server": false}`) so the two agree instead of relying on override precedence.
**[NEEDS CI PROOF]** P2.

**R2 — Culture-sensitive `ToString`/interpolated date formats without `InvariantCulture` across the Admin UI and
two persisted key generators.** Sites: `Analytics/ExportQueryCatalog.cs:153` (`{nowUtc:yyyyMMdd-HHmmss}`, the
**downloaded export filename**), `Ingestion/AdminIngestionStore.cs:952` and `Jobs/PipelineJobs.cs:18,29`
(`{…:yyyyMMddHHmm}` inside `kind:manual:source:<bucket>:guid` **logical run keys**, i.e. idempotency/dedup keys
stored in SQLite), `Components/AdminQueryStatus.razor:10` (`"N0"`), `TelemetryControls.razor:64,81` (`"F1"`),
`StorageHealth.razor:80,99,126`, `AdminChartDataTable.razor:25`, `AdminChartPanel.razor:332,370,393`,
`AdminFilterBar.razor:52`. `yyyy`/`MM`/`dd` resolve through the culture's **calendar** and digit table, not just its
separator: an ICU default that lands on `th-TH`/`ar-SA`/`ar-EG`-shaped settings turns a run key's minute bucket into
a 5-digit Hijri/Chula year and an export name into Arabic-Indic digits. On Linux the culture comes from
`LC_ALL`/`LANG` (unset in this image) through ICU, which is *not* the same as the Windows dev machine's
`CurrentCulture`, and nothing in `src/` pins it (no `InvariantGlobalization` in the Admin csproj, unlike
`tools/DbMigrationTests.csproj:11`; no `UseRequestLocalization`). The persisted run-key half makes this a data issue,
not just a display one. Smallest fix: add `CultureInfo.InvariantCulture` at those ~12 sites (one-line edits), or set
`<InvariantGlobalization>true</InvariantGlobalization>` in `MostaqlK.Admin.csproj` — which is the cheapest single
guarantee for a server-rendered app with no per-user localization, and makes the container's culture equal to the
invariant culture the code already assumes everywhere else.

**R3 — `Environment.NewLine` makes generated file bytes platform-dependent.**
`Analytics/AnalyticsOperationLog.cs:38` writes the audit JSONL with `json + Environment.NewLine`, and
`Services/Diagnostics/InteractionLogger.cs:194` the diagnostics log with `entry.Append(Environment.NewLine)`. Both
are consumed by line-tails only (`grep`-based runbooks in `docs/postmoterm/*`), so nothing breaks today — but the
same file can contain `\r\n` lines from a Windows run and `\n` lines from a container run, and any future byte-exact
golden test or `sha256` audit of `analytics-operations.jsonl` diverges by platform. Note `InteractionLogger.cs:220`
`File.AppendAllText(path, line, Encoding.UTF8)` also emits a **BOM at file creation** (same on both platforms, but
surprising for `grep`-style tooling). Smallest fix: one `+ '\n'` / `Environment.NewLine` → `"\n"` in each of the two
lines, and `new UTF8Encoding(false)` for the interaction log.

**R4 — The shutdown budget is exactly the platform drain, and the one timeout that is set does not bound the part
that can hang.**
`Program.cs:51` `HostOptions.ShutdownTimeout = 15 s` and `Program.cs:218` Hangfire `ShutdownTimeout = 15 s` sum to
the 30 s `drainingSeconds` (`railway.json:9`) with **zero margin**, and documented host behaviour is that
`ShutdownTimeout` bounds middleware/`IApplicationBuilder` drain, not `IHostedService.StopAsync`. So the real worst
case is drain(15 s) + max(Hangfire stop ≤ 15 s + `ServerTimeout` bookkeeping, `IngestionBackgroundService.StopAsync`
15 s + `await base.StopAsync(...)` which awaits `Task.WhenAll(_workers)` unbounded —
`Ingestion/IngestionBackgroundService.cs:54-63`) → SIGKILL mid-DuckDB-checkpoint or mid-SQLITE-WAL-write. WAL makes
the SQLite side self-healing on the next boot (the `-wal`/`-shm` replay), so this is "degrades", not "corrupts" —
but it also means `/health/ready` can keep answering 200 right up to a hard kill. Smallest fix: cut
`ShutdownTimeout` to 8 s and Hangfire's to 8 s (≈16 s worst case inside a 30 s drain) and prove it with P3.

**R5 — Disk pressure is measured through an API whose path semantics differ per OS, and the Windows evidence trail
never exercised it.** `AnalyticsResourceProbe.cs:26-31` deliberately passes a *deep* path
(`NearestExistingDirectory(dataRoot)` → `/data`, or `C:\…\admin-runtime` on the dev box) to `new DriveInfo(path)`
to honour `docs/adr/ADR-0011:50-51` ("Disk pressure is measured on the mount that holds `Admin:DataRoot`").
On Linux the drive properties go through a mount-point-based `statvfs`, so whether `Name` was normalized to the path
root decides between "the volume's free space" and "the image layer's free space" — and on Windows `DriveInfo`
accepts a drive root, which makes the deep-path call a likely `ArgumentException`, swallowed by
`AnalyticsResourceProbe.cs:35`. If that is the case, every local/CI Windows "production-like" run reported
`total = free = 0` → `diskRatio = 1` (`:42`) → `CriticalDiskPressure = false` forever, and the disk-shed path was
never once executed before Linux. Smallest fix: replace `DriveInfo` with an explicit `statvfs`-equivalent —
`DriveInfo.GetDrives().FirstOrDefault(d => …)` is not it; the portable form is `new DriveInfo(Path.GetPathRoot(fullPath))`
plus a fallback that asserts `TotalSize > 0` and logs when it is not. **[NEEDS CI PROOF]** P4.

**R6 — The readiness write-probe names only one of the two ways Linux reports an unwritable file.**
`Health/AdminDatabaseHealthCheck.cs:90-100` opens `FileAccess.ReadWrite` and catches
`UnauthorizedAccessException` to produce "the store is read-only". On Linux a read-only mount raises
`IOException` (EROFS) and a missing-parent/permission problem raises `UnauthorizedAccessException` or
`DriveNotFoundException`, so the first case falls to the generic `catch (Exception)` at `:128-131` and the operator
gets "Admin storage or source readiness is unavailable" instead of the actionable message, while Railway restarts a
container whose real problem is volume ownership. Smallest fix: add `IOException` to the `catch` at `:97` and keep the
"The {store.Name} SQLite store is not writable" wording.

**R7 — The committed Linux publish evidence predates the audited tree, so the shipped native graph is unproven for
dev100+.** `admin-linux-publish-{final,dev97,dev98}` are dated Nov 29 20:48 / Nov 30 04:31 / Nov 30 05:18 while
`src/MostaqlK.Admin/MostaqlK.Admin.csproj` was last written Dec 1 12:18 and `docs/decisions/states.md:60` already
warns that the "220/220" figure belongs to dev98. One visible symptom: `ZiggyCreatures.FusionCache.dll` is in those
publish folders but **does not exist anywhere in `src/` or `tests/`** (grep) — i.e. the artifact is from an earlier
dependency set (ADR-0017 removed unused Admin dependencies). Smallest fix: re-run the publish evidence against this
tree before the deploy, in the same folder shape so `libduckdb.so`/`libe_sqlite3.so`/`wwwroot/` are re-checked.

**R8 — The local "production-like" run does not publish the graph that ships.**
`tools/admin-e2e.ps1:303` runs `dotnet publish src/MostaqlK.Admin/MostaqlK.Admin.csproj -c Release -o $PublishDirectory
/p:UseAppHost=false` — **no `-r linux-x64`** — so the artifact the browser suite validates is a RID-neutral Windows
publish with `runtimes/win-x64/native/duckdb.dll`, while the image contains the flattened
`linux-x64` graph with `libduckdb.so` (`Dockerfile:13`). Every "the Admin runs in Production mode with the published
wwwroot" claim therefore covers ASP.NET/Blazor behaviour but **zero** Linux native/path/culture behaviour.
Smallest fix: add a `-PublishRID linux-x64` option to the publish call and assert the two `.so` files exist in the
output (this can even be a Windows-hosted cross-publish; `admin-linux-publish-*` proves it works from here).

**R9 — Two case-insensitive comparisons over paths that a case-sensitive filesystem treats as distinct.**
`Analytics/DuckDbAnalyticsProjection.cs:13` keys `AnalyticsTemporaryFiles.Active` by
`Path.GetFullPath(path)` with `StringComparer.OrdinalIgnoreCase`, and `:1388` gates the temp sweep on
`file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)`. Harmless while every name is
`.<guid:N>.<format>.tmp` (all lowercase), but on Linux the comparer is now *wrong in the permissive direction* —
two names differing only in case collide in the dictionary, and a user-created `FOO.TMP` under `/data/tmp/analytics`
becomes eligible for deletion. Smallest fix: `Path.DirectorySeparatorChar == '\\' ? OrdinalIgnoreCase : Ordinal`
(the pattern already used correctly at `AssetDownloadService.cs:171`), or `StringComparer.Ordinal` plus the same
switch.

### NIT

**N1 —** `AdminOptions.cs:30` `Path.IsPathFullyQualified(DataRoot)` is `true` for `/data` on Linux and `false` on
Windows, so the shipped `appsettings.json:3` default makes the image correct and a bare Windows
`dotnet MostaqlK.Admin.dll` throw "Admin:DataRoot must be an absolute path" before it logs anything. The harnesses
always inject `Admin__DataRoot` (`scripts/run-admin.ps1:15`, `tools/admin-e2e.ps1:223`), so this is only a
first-run-on-Windows surprise. Fix: mention it in `docs/deployment/railway.md`'s Optional table (or accept
drive-relative roots in the message).
**N2 —** `Dockerfile:10` passes no `-p:Channel`, so the container always compiles
`ChannelIdentity.Stable.cs` even though this is the canary worktree (`docs/decisions/states.md:36`). Inert today —
`grep -rn "LayerContext" src/MostaqlK.Admin` → 0 hits — but it is a silent identity divergence between the image and
the canary desktop builds; worth one comment line next to `Engine.csproj:25-30`.
**N3 —** `railway.json:9` `"drainingSeconds": "30"` is a JSON string while `:8` `healthcheckTimeout` is a number.
If the schema expects an integer the value is dropped and Railway's default applies (also 30 s) — no behavioural
difference, but it is an unproven field.
**N4 —** `SearchIndex/FtsSchema.sql` is referenced by `FtsQueryService.cs:10` as if it were the schema's home, but no
code or csproj reads or copies it; unlike `Migrations/*.sql` it has no in-code twin, so the "reference copy"
contract is one file short of being true.
**N5 —** `App.razor` loads `_content/MudBlazor/MudBlazor.min.js` (`:28`) but no `MudBlazor.min.css`, and no page adds
it via `HeadContent`; the asset *is* published (`wwwroot/_content/MudBlazor/MudBlazor.min.css`). Platform-neutral,
listed only because the brief asked for every `_content` mismatch.
**N6 —** `Services/PipelineCoordinator.cs:769-781` relies on `IHostingStartup`, which ASP.NET Core only discovers
from `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES`; neither `Dockerfile` nor `appsettings.json` sets it, so
`RecoverManualRunsAsync` may never run at startup. Not portability — surfaced because it is a container-config
assumption (`docs/deployment/railway.md` says nothing about it).
**N7 —** `Components/AdminRuntimeSettings.cs:10` defaults `WorkerCount = 4` while `AdminOptions.cs:12` defaults
`HangfireWorkerCount = 2` **and** `appsettings.json:4` ships `"HangfireWorkerCount": 2`. `Program.cs:102` tests
`builder.Configuration["Admin:HangfireWorkerCount"] is null` to decide "the operator explicitly configured it" — but
`appsettings.json` already supplies a value, so on the container that test is never null and a worker count saved
through the settings UI is silently ignored. Same on both OSes; noted because `docs/deployment/railway.md` documents
the opposite ("An explicitly configured value outranks the number saved by the settings UI").

### Verified-good (so the next reviewer does not re-litigate it)

No `DllImport`/`LibraryImport`/`NativeLibrary`/P-Invoke/`RuntimeInformation`/`OperatingSystem.*`/
`Environment.SpecialFolder`/`AppContext.BaseDirectory`/`FileSystemWatcher`/`Process.Start`/
`Environment.FailFast`/named-mutex/`SupportedOSPlatform` use anywhere in `src/`; the only `#if` in the shipped graph
is `DEBUG`; no `RuntimeInformation`-free OS branch is needed because `CurrentPlatform.Initialize(AppPlatform.Headless)`
(`Program.cs:43`) is the platform seam and `PlatformCapability<T>.Resolve` (`PlatformCapability.cs:36-61`) returns
`null` for Headless by design. No drive letters, no backslash path literals, no `Path.Combine` component with an
embedded separator. All atomic writes are same-directory temp + `File.Move` (`= rename(2)` on Linux). JSON/UTF-8
settings are written BOM-less (`JsonSettingsRepository.cs:141`). CSV export bytes are pinned
(`ExportService.cs:344-345`). Hangfire uses `TimeZoneInfo.Utc` and no Windows tz id; `tzdata` ships in the image and
only the `UTC` id is ever resolved. DuckDB is configured with `TempDirectory` on the volume and extension
autoload/autoinstall **disabled**, so it needs no network and no `$HOME`. Data Protection keys, all databases, all
archives and all logs live under one knob (`Admin__DataRoot`). Every static asset reference matches its on-disk name
character-for-character and the published `wwwroot/` + `_content/` layout was verified in a real `linux-x64` publish
artifact. `cookies.txt`/`MOSTAQLK_COOKIE_*` filesystem fallbacks are `#if DEBUG` and therefore absent from the image.
`.sh`/hook line endings are pinned LF and are excluded from the build context by `.dockerignore`. Migration `.sql`
reference copies agree with their in-code constants (§1.7).

---

## 3. Open questions and blockers

1. **Is `libstdc++6` in `mcr.microsoft.com/dotnet/aspnet:10.0`?** Decides whether C2 is a build-time install or a
   one-line assertion. Not answerable from this machine (no Docker, and the dotnet-docker Dockerfile paths 404'd).
2. **Does the container's cgroup expose v2 files at the root of `/sys/fs/cgroup`?** Railway's cgroup-version and
   `cgroupns` choice decides which of C1's three branches (v2 present / v1 present / neither) the app takes, and
   therefore whether the governor over- or under-reacts. `docs/decisions/states.md:56` already records container
   execution as blocked.
3. **What is `CultureInfo.CurrentCulture` inside the container?** Everything in R2/C3 hinges on it; the Dockerfile
   sets neither `LANG` nor `InvariantGlobalization`. (Blocked: needs a Linux runtime.)
4. **Does MSBuild on Linux honor `Compile Remove="Core\Platform\…"`?** (C4.) Decides "image does not build" vs "fine".
5. **Is `docker stop` actually graceful inside 30 s?** (R4.) `docs/decisions/states.md:26` and
   `docs/deployment/railway.md` ("What has not been proven here") both leave container/SIGTERM/memory validation open.
6. **Does `new DriveInfo("/data")` report the volume or the image layer?** (R5.) `ADR-0011:50-51` asserts the volume.
7. **`DuckDB.NET.Data.Full 2.0.1-preview.1` on a Linux RID** — the `-preview.1` floor ships a 96 MB debug-ish
   `libduckdb.so`; is a non-preview (or `-slim`) binding intended before this ships? Memory budget and image size both
   depend on it, and `ADR-0011:14` budgets 128 MB for DuckDB inside a 512 MB container alongside a 160 MB heap.
8. **Is `-r linux-x64 --self-contained false` + `UseAppHost=false` the final word?** The committed evidence folders
   *do* contain an `MostaqlK.Admin` ELF apphost (dev97/dev98), i.e. they were produced without that flag, so the
   artifact does not exactly match `Dockerfile:16`.

---

## 4. Suggested next actions

Ordered; every command is one the main agent can run (I ran none of them) and each closes a named uncertainty.

**P1 — C4, in 30 seconds, on any Linux box or in the existing CI job.**
```bash
docker build --target build -t mostaqlk-admin-build . && \
docker run --rm --entrypoint sh mostaqlk-admin-build -c \
  "cd /src && dotnet msbuild src/MostaqlK.Engine/MostaqlK.Engine.csproj -getItem:Compile | grep -c ChannelIdentity"
```
Expected `1`. A `2` means both channel files compiled and the publish either fails with CS0102 or ships the wrong
identity — either way the fix is the two slashes in `MostaqlK.Engine.csproj:26,29`.

**P2 — C2 + R1 + the whole native graph, one shot in CI:**
```bash
docker run --rm mostaqlk-admin:ci sh -c 'ldd /app/libduckdb.so | grep -E "not found|=>" ; echo "---"; \
  ls -l /app/libduckdb.so /app/libe_sqlite3.so /app/MostaqlK.Admin.deps.json'
docker run --rm -e Admin__DataRoot=/tmp/d mostaqlk-admin:ci dotnet /app/MostaqlK.Admin.dll --metadata
```
…plus `docker run --rm mostaqlk-admin:ci dotnet-exec -e 'Console.WriteLine(System.Runtime.GCSettings.IsServerGC)'`
(or read it from the app's own Telemetry page) to settle the `DOTNET_gcServer=0` vs `System.GC.Server: true` order.

**P3 — R4, signal behaviour, timed:**
```bash
docker run -d --name adm -v admvol:/data -e ADMIN_EMAIL=a@b.c -e ADMIN_PASSWORD=… mostaqlk-admin:ci
sleep 40; time docker stop -t 35 adm; docker logs adm | tail -40
```
Pass = "Application is shutting down…" appears, elapsed < 30 s, no `SIGKILL`. Then
`docker exec adm ls /data` should show no leftover `*.tmp`/`.tmp` files
(`JsonSettingsRepository.cs:166-180`, `DuckDbAnalyticsProjection.Archive.cs:819`, `ExportService.cs:297-308`).

**P4 — C1 + R5 + Q2 + Q3, one diagnostic boot.** Add nothing to the app; run these in the container and diff against
the Telemetry page's numbers:
```bash
docker run --rm -it -v admvol:/data --entrypoint sh mostaqlk-admin:ci
  cat /sys/fs/cgroup/memory.max /sys/fs/cgroup/memory.current 2>/dev/null
  cat /sys/fs/cgroup/memory/memory.limit_in_bytes 2>/dev/null      # v1; note the 9223372036854771712 sentinel
  grep -m1 anon /sys/fs/cgroup/memory.stat 2>/dev/null
  df -B1 / /data; readlink -f /data; stat -f -c '%a %b %s' /data /
  echo "LANG=$LANG LC_ALL=$LC_ALL TZ=$TZ"; ls /usr/share/zoneinfo/UTC
  dotnet-exec -e 'System.Globalization.CultureInfo.CurrentCulture.Name + " | cal=" + System.Globalization.CultureInfo.CurrentCulture.Calendar.GetType().Name + " | sep=" + 1234.5.ToString("N1")'
```
Any `df` mismatch versus `AnalyticsResourceProbe`'s `DiskTotalBytes` is R5; any current culture that is not `en-US`
or empty is R2; a `memory.max` of `max` or an absent-but-v1-unlimited host is C1's silent branch.

**P5 — Cheap, no runtime needed, do now:**
(a) re-collect `admin-linux-publish-*` against the dev100+ tree so `libduckdb.so`/`libe_sqlite3.so`/`wwwroot/` are
proven for the graph that actually ships (R7); (b) add `-r linux-x64` to the publish in `tools/admin-e2e.ps1:303`
behind a switch so the browser suite exercises the shipped native layout (R8); (c) one-line
`CultureInfo.InvariantCulture` sweep of the ~12 sites in R2, or `<InvariantGlobalization>true</InvariantGlobalization>`
in `MostaqlK.Admin.csproj`; (d) fix the three `ToLocalTime().ToString("g")` call sites (C3); (e) swap
`Core\Platform\…` → `Core/Platform/…` in `MostaqlK.Engine.csproj:26,29` regardless of P1's answer — it is free.

**P6 — Doc corrections so the next reviewer does not repeat me:** `docs/deployment/railway.md` should state the
`libstdc++6` dependency, the "container TZ is UTC so all times are UTC" rule, and that the local production-like run
publishes for no RID; `docs/adr/ADR-0011:50-51` should not claim the mount-specific disk probe is proven until P4
passes; `docs/decisions/states.md:26` stays open until P1–P4 are green.
