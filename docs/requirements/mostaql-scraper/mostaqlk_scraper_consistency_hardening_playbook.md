# MostaqlK Admin — Production Scraper Hardening & Memory-Bounded Engineering Playbook

> **Target Stack:** .NET 10 (`MostaqlK.Engine` + `MostaqlK.Admin` Blazor Interactive Server), `HtmlAgilityPack`, SQLite (WAL), DuckDB 2.0.1 LTS, and the Anti-Starvation DWRR Scheduler running 24/7 on swapless Linux containers (Render / Railway, $512\text{ MB}$ to $1\text{ GB}$ RAM).

## 1. The Core Engineering Laws

A scraper that runs cleanly for 20 minutes on a developer workstation routinely dies with an uncatchable kernel `SIGKILL` (exit code `137`) after 6–48 hours inside a constrained Linux container. Consistent, production-grade operation requires enforcing three non-negotiable systems invariants across **both ingestion and data export**:

### Law 1: The Fundamental Law of Memory Invariance

$$
\text{Memory Residency} = O(\text{Concurrency}), \quad \text{NOT } O(\text{Total Projects Scraped or Exported})
$$

Whether `MostaqlK.Admin` has ingested $1{,}000$ projects or $1{,}000{,}000$ snapshots—and whether an admin exports $50$ rows or $500{,}000$ rows—resident memory must remain a flat sawtooth bounded strictly by active worker slots $C$, active export slots $E$, and fixed buffer windows $B_{\max}$.

### Law 2: Linux Cgroup Accounting (Not Just .NET GC Heap)

Inside Render/Railway containers (swap $= 0\text{ MB}$), the Linux kernel enforces hard memory limits via **cgroups v2** (`/sys/fs/cgroup/memory.current` vs. `memory.max`), which bills **every byte across four pools**:

$$
\text{memory.current} \approx \text{Managed .NET Heap} + \text{Native Off-Heap (SQLite, DuckDB, glibc)} + \text{Linux Page Cache (File I/O)} + \text{Kernel Slab / Sockets}
$$

Even if `.NET GC.GetTotalMemory()` reports $90\text{ MB}$, un-evicted file writes (SQLite WAL, Parquet archives, temporary export dumps, debug logs) or fragmented glibc arenas inside native libraries (`e_sqlite3`, `libduckdb.so`) will push `memory.current` past $100\%$ and trigger `SIGKILL`.

### Law 3: Explicit Container Memory Partitioning

Never let .NET, SQLite, DuckDB, exports, and Linux page cache compete blindly for the same ceiling. Partition memory explicitly by container tier:

| Memory Pool | $512\text{ MB}$ Container Budget | $1\text{ GB}$ Container Budget | Enforcement Mechanism |
| :--- | :--- | :--- | :--- |
| **.NET 10 Managed Heap** (Blazor + Pipeline + Cache) | $180\text{ MB}$ | $380\text{ MB}$ | `DOTNET_GCHeapHardLimit` + `DOTNET_gcServer=0` |
| **DuckDB 2.0 LTS Native Engine** | $128\text{ MB}$ | $256\text{ MB}$ | `SET memory_limit='...'` + disk-spilling aggregations |
| **SQLite WAL Page Cache** | $16\text{ MB}$ | $32\text{ MB}$ | `PRAGMA cache_size = -8000` (per pooled conn cap) |
| **In-Flight Byte-Budgeted Channel & Export Buffers** | $16\text{ MB}$ | $32\text{ MB}$ | Weighted `ByteBudgetedChannel<T>` + `64 KB` streaming buffers |
| **OS Page Cache, Sockets, glibc Overhead & Headroom** | $172\text{ MB}$ | $324\text{ MB}$ | `MALLOC_ARENA_MAX=2` + `fdatasync`/`posix_fadvise` eviction |

---

## 2. The 5-Layer Hardened Architecture (Ingest, Storage, Egress & Governance)

```mermaid
graph TD
    subgraph L1["Layer 1: Ingest & Transport (Constant 64 KB Windows)"]
        NET[Mostaql HTTP Stream] --> POOL[Single Pooled SocketsHttpHandler]
        POOL --> HEAD[ResponseHeadersRead + 2 MB Cap]
        HEAD --> ARRP[64 KB ArrayPool<byte> Buffer]
        ARRP --> PARSE[Immediate Parse & Drop HtmlDocument]
    end

    subgraph L2["Layer 2: Concurrency & Byte-Weighted Backpressure"]
        DWRR[Anti-Starvation DWRR Scheduler<br/>P1 Floor + 6:3:2 Quanta] --> BCHAN[ByteBudgetedChannel<T><br/>Strict 16-32 MB Byte Ceiling]
        PARSE --> BCHAN
        BCHAN --> WRK[4 Bounded Enrichment Workers]
    end

    subgraph L3["Layer 3: Single Store of Truth & Zero-Cache I/O"]
        WRK --> SQLITE[SQLite WAL: admin_live.db<br/>cache_size=-8MB, Keyset Queries Only]
        WRK --> DUCK[DuckDB 2.0: VARIANT Telemetry<br/>memory_limit + Disk Spill]
        SQLITE -.-> PARQ[Daily Streaming ZSTD Parquet Archive]
        PARQ -.-> FADV[fdatasync + posix_fadvise DONTNEED]
    end

    subgraph L4["Layer 4: Zero-Buffer Streaming Egress (Exports)"]
        UI[Blazor Download Link<br/>No SignalR JSInterop Blobs] --> GATE[Export Gate: SemaphoreSlim 1-2]
        GATE --> PATHA[Path A: CSV/NDJSON<br/>SequentialAccess Reader -> 64 KB Kestrel Stream]
        GATE --> PATHB[Path B: Parquet/Full Cohort<br/>DuckDB COPY -> 64 KB ArrayPool -> Evict & Delete]
        SQLITE -.-> PATHA
        DUCK -.-> PATHA
        DUCK -.-> PATHB
    end

    subgraph L5["Layer 5: Autonomous Cgroup Memory Governor"]
        MON[Cgroup Poller: every 10s<br/>/sys/fs/cgroup/memory.current] -.->|Soft >= 75%| SOFT[Evict File Page Caches<br/>SQLite shrink_memory + GC]
        MON -.->|Hard >= 88%| HARD[Freeze Cold Lane & Gate Exports<br/>LOH Compact + malloc_trim 0]
    end
```

### Core Ownership Invariant

* A singleton **`CgroupMemoryGovernor`** owns container-level memory health by sampling `/sys/fs/cgroup` and coordinating tiered cache shedding, DWRR throttling, and export gating.
* A scoped **`PipelineBackgroundHost`** strictly owns the lifecycle of `SocketsHttpHandler`, `ByteBudgetedChannel<T>`, SQLite WAL checkpoints, and DuckDB `CHECKPOINT` flushes, guaranteeing deterministic cleanup on `SIGTERM`.
* Dedicated **ASP.NET Core Minimal API Export Endpoints** strictly own bulk dataset egress—completely decoupled from Blazor SignalR circuit memory.

---

## 3. Ingestion, Concurrency & Storage Hardening (.NET 10 / C#)

### Layer 1: Socket Hygiene, LOH Protection & DOM Disposal

#### 1. Eliminate `HttpClient` Socket Exhaustion (`TIME_WAIT`)

Never instantiate `new HttpClient()` per request or per scrape cycle. Register **one** singleton `SocketsHttpHandler` in `MostaqlK.Engine/DependencyInjection.cs` with strict timeouts and DNS refresh:

```csharp
services.AddSingleton(sp =>
{
    var handler = new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
        MaxConnectionsPerServer = 8, // Matches 4 workers + P1 + headroom
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        UseCookies = true
    };

    var client = new HttpClient(handler, disposeHandler: true)
    {
        Timeout = TimeSpan.FromSeconds(30) // Never allow infinite hangs
    };

    // Impersonate desktop Chrome headers required by mostaql.com
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 ...");
    client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ar,en-US;q=0.9,en;q=0.8");
    return client;
});
```

#### 2. Stream Responses with `ResponseHeadersRead` & Avoid LOH ($\ge 85\text{ KB}$) Fragmentation

In .NET, any `byte[]` or `string` allocation $\ge 85{,}000$ bytes lands directly on the **Large Object Heap (LOH)**, which is not compacted during Gen 0/1 GC cycles. Always read response bodies through a **64 KB pooled buffer** with a hard payload ceiling (rejecting malformed multi-megabyte HTML error pages before parsing):

```csharp
public static async Task<string> ReadBoundedHtmlAsync(
    HttpClient client,
    string url,
    int maxBytes = 2 * 1024 * 1024, // 2 MB hard HTML cap
    CancellationToken ct = default)
{
    using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
    response.EnsureSuccessStatusCode();

    if (response.Content.Headers.ContentLength is long len && len > maxBytes)
        throw new InvalidOperationException($"Payload ({len} bytes) exceeded {maxBytes}-byte safety cap.");

    await using var stream = await response.Content.ReadAsStreamAsync(ct);
    byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024); // 64 KB < 85 KB LOH threshold
    using var ms = new MemoryStream(capacity: 32 * 1024);

    try
    {
        int read;
        long total = 0;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, 64 * 1024), ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidOperationException($"Stream exceeded {maxBytes}-byte safety cap.");
            ms.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
    finally
    {
        ArrayPool<byte>.Shared.Return(buffer);
    }
}
```

#### 3. Defeat HTML DOM Amplification ($5\times\text{–}10\times$ Heap Expansion)

`HtmlAgilityPack` expands a $250\text{ KB}$ raw HTML page into $1.5\text{–}2.5\text{ MB}$ of managed DOM node objects.

* **Rule:** Parse inside a tight local method scope, project immediately into compact DTOs (`ProjectDetails`, `ProjectSnapshot`, `ProjectBid`, `ParserTelemetryEntry`), and let the `HtmlDocument` and raw `html` string go out of scope **before** awaiting database writes or pushing onto downstream channels.
* **Never** store raw HTML strings on domain models, exception messages, or `FusionCache` entries.

---

### Layer 2: Byte-Budgeted Backpressure Channels

Bounding queues by discrete item count (e.g., `Channel.CreateBounded<T>(200)`) is a classic container OOM trap because scraped payloads vary across orders of magnitude:

$$
200 \text{ items} \times 4\text{ KB} = 800\text{ KB (Safe)} \quad \text{vs.} \quad 200 \text{ items} \times 2\text{ MB} = 400\text{ MB (Instant Container OOM)}
$$

Enforce strict **byte-weighted backpressure** (tracked in $1\text{ KB}$ permit units) so producers suspend asynchronously whenever in-flight memory hits the ceiling:

$$
\sum_{i=1}^{k} \text{EstimatedKB}(\text{item}_i) \le \text{MaxBudgetKB}
$$

```csharp
public sealed class ByteBudgetedChannel<T>
{
    private readonly Channel<(T Item, int CostKb)> _channel;
    private readonly SemaphoreSlim _kbPermits;
    private readonly int _maxBudgetKb;

    public ByteBudgetedChannel(int maxBudgetBytes = 16 * 1024 * 1024, int maxSlots = 256)
    {
        _maxBudgetKb = Math.Max(1, maxBudgetBytes / 1024);
        _kbPermits = new SemaphoreSlim(_maxBudgetKb, _maxBudgetKb);
        _channel = Channel.CreateBounded<(T, int)>(new BoundedChannelOptions(maxSlots)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });
    }

    public async ValueTask WriteAsync(T item, int estimatedBytes, CancellationToken ct)
    {
        int costKb = Math.Clamp((estimatedBytes + 1023) / 1024, 1, _maxBudgetKb);
        int acquired = 0;

        try
        {
            while (acquired < costKb)
            {
                await _kbPermits.WaitAsync(ct);
                acquired++;
            }

            await _channel.Writer.WriteAsync((item, costKb), ct);
        }
        catch
        {
            if (acquired > 0)
                _kbPermits.Release(acquired);
            throw;
        }
    }

    public async IAsyncEnumerable<T> ReadAllAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var (item, costKb) in _channel.Reader.ReadAllAsync(ct))
        {
            try
            {
                yield return item;
            }
            finally
            {
                _kbPermits.Release(costKb);
            }
        }
    }

    public void Complete() => _channel.Writer.TryComplete();
}
```

---

### Layer 3: Storage Discipline, Single Store of Truth & Kernel Page-Cache Eviction

#### 1. The Single Store of Truth Rule

* **Zero Duplicate Blob Writes:** Persist extracted fields once into `admin_live.db` (SQLite) and shredded mismatch diagnostics into `analytics.duckdb` (`VARIANT`). Never dump raw HTML into JSONL checkpoints, Sentry breadcrumbs, or debug logs.
* **Strict Log Rotation:** Cap local log files (e.g., Serilog `fileSizeLimitBytes: 5_242_880`, `retainedFileCountLimit: 2`) and forbid leaving `LogLevel.Debug` permanently enabled in production.

#### 2. SQLite WAL & DuckDB 2.0 LTS Engine Discipline

Execute these pragmas on every `admin_live.db` connection open:

```sql
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA busy_timeout = 5000;
PRAGMA cache_size = -8000;        -- Hard cap at 8 MB per connection (prevents 64 MB+ bloat)
PRAGMA wal_autocheckpoint = 4000; -- Prevent unbounded .db-wal file growth
```

And during `DatabaseMaintenanceJob` (every 6 hours) and graceful shutdown:

```sql
PRAGMA wal_checkpoint(TRUNCATE);  -- Resets admin_live.db-wal back to 0 bytes
PRAGMA shrink_memory;             -- Releases idle SQLite heap buffers
```

For `analytics.duckdb` (DuckDB 2.0.1 LTS):

* Cap memory explicitly (`SET memory_limit = '128MB'` on 512 MB hosts; `'256MB'` on 1 GB hosts) and `SET threads = 2;`. DuckDB 2.0's **disk-spilling aggregations** automatically spill large `GROUP BY` / `QUANTILE_CONT` operations to `/tmp` instead of crashing the container.
* Cap `FusionCache` / `MemoryCache` with an explicit `SizeLimit` so dashboard query caching stays strictly bounded ($\le 20\text{ MB}$).

#### 3. Kernel Page-Cache Eviction (`fdatasync` + `posix_fadvise`)

In Linux containers, writing a $50\text{ MB}$ Parquet archive or streaming a large export file pins $50\text{ MB}$ inside the kernel page cache billed to `memory.current`. Calling `posix_fadvise(POSIX_FADV_DONTNEED)` on **dirty** pages is a **silent kernel no-op**—you **must** invoke `fdatasync()` immediately beforehand:

```csharp
using System.Runtime.InteropServices;

public static partial class LinuxPageCacheEvictor
{
    private const int POSIX_FADV_DONTNEED = 4;

    [LibraryImport("libc", SetLastError = true)]
    private static partial int fdatasync(int fd);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int posix_fadvise(int fd, long offset, long len, int advice);

    [LibraryImport("libc")]
    private static partial int malloc_trim(nuint pad);

    /// <summary>
    /// Flushes dirty pages and drops a file from the Linux container's cgroup page cache.
    /// Call after Parquet archival, SQLite checkpoints, streaming exports, and before deleting temp files.
    /// </summary>
    public static void DropFileCache(string path)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(path))
            return;

        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            DropHandleCache(handle);
        }
        catch
        {
            // Best-effort kernel hint; never crash business flow
        }
    }

    public static void DropHandleCache(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsLinux() || handle.IsInvalid || handle.IsClosed)
            return;

        bool refAdded = false;
        try
        {
            handle.DangerousAddRef(ref refAdded);
            int fd = (int)handle.DangerousGetHandle();
            _ = fdatasync(fd);
            _ = posix_fadvise(fd, 0, 0, POSIX_FADV_DONTNEED);
        }
        catch
        {
            // Best-effort kernel hint
        }
        finally
        {
            if (refAdded) handle.DangerousRelease();
        }
    }

    public static void TrimNativeArenas()
    {
        if (OperatingSystem.IsLinux())
        {
            try { _ = malloc_trim(0); } catch { }
        }
    }
}
```

---

## 4. Zero-Cache Streaming Exports & Keyset Pagination (Egress Hardening)

The most common production OOM mistake in admin dashboards occurs **on export**, not during ingestion: an engineer builds a leak-free scraper, then writes an export button that calls `ToListAsync()` on the database, builds a giant `StringBuilder` or `MemoryStream`, and kills the container the first time an admin downloads 6 months of snapshots.

### A. The 4 Export OOM Traps in Blazor Server + DuckDB 2.0

| Trap | Anti-Pattern to Ban | Why It Kills a $512\text{ MB}$ Container |
| :--- | :--- | :--- |
| **1. `ToListAsync()` / `DataTable` Materialization** | `var rows = await repo.GetAllProjectsAsync();` followed by CSV/JSON serialization. | Loads $O(N)$ strings and DTOs onto the .NET heap and LOH. $200\text{k}$ snapshots $\times \sim 1\text{ KB} = 200+\text{ MB}$ spike before byte 1 is transmitted. |
| **2. Blazor SignalR Circuit Export (`JSInterop`)** | Generating a `byte[]` or `MemoryStream` inside a `.razor` `@onclick` handler and sending it via `DotNetStreamReference` or base64. | Pins payload buffers inside the SignalR circuit RAM and WebSocket frames, starving concurrent UI connections. |
| **3. `MemoryStream` / Sync Kestrel I/O** | Writing to `MemoryStream` (`ms.ToArray()`) or calling synchronous `writer.Flush()` on `HttpResponse.Body`. | `MemoryStream` doubles its LOH backing array exponentially; synchronous `Flush()` throws `InvalidOperationException` under Kestrel. |
| **4. Kernel Page-Cache Retention on Temp Exports** | DuckDB writes a $120\text{ MB}$ temp `.parquet`/`.csv` file, ASP.NET streams it, and calls `File.Delete()` without evicting page cache. | Linux bills the $120\text{ MB}$ file cache to `memory.current` until memory pressure spikes; concurrent scrapes trigger instant `SIGKILL`. |

### B. Export Concurrency Gate & Blazor Trigger Pattern

* **Trigger Rule:** In MudBlazor / Blazor UI, **never** serialize database exports inside `@onclick`. Use a standard browser download link (`<MudButton Href="/api/admin/export/snapshots?days=90" Target="_blank">`) pointing to a protected ASP.NET Core Minimal API endpoint (`RequireAuthorization()`).
* **Concurrency Gate:** Wrap all bulk export endpoints behind a singleton `SemaphoreSlim(1, 1)` (on $512\text{ MB}$ containers) or `SemaphoreSlim(2, 2)` (on $1\text{ GB}$ containers) with a short wait timeout (returning `HTTP 429 Too Many Requests` if another bulk export is already running or if `CgroupMemoryGovernor` is in **Hard Relief**).

### C. Path A: Direct Row-by-Row Streaming Endpoint (CSV / NDJSON)

For CSV and NDJSON exports, stream directly from `DbDataReader` with `CommandBehavior.SequentialAccess` into Kestrel's `HttpResponse.Body` using a **fixed 64 KB `StreamWriter`** and periodic async flushes (respecting TCP backpressure from slow client connections):

```csharp
public static class AdminExportEndpoints
{
    private static readonly SemaphoreSlim ExportGate = new(1, 1); // 1 concurrent bulk export on 512 MB host

    public static void MapAdminExports(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/export").RequireAuthorization();

        // PATH A: Zero-Buffer Streaming CSV (O(1) 64 KB RAM regardless of row count)
        group.MapGet("/snapshots.csv", async (
            DuckDbConnectionFactory dbFactory,
            CgroupMemoryGovernor governor,
            HttpResponse response,
            int? lastDays,
            CancellationToken ct) =>
        {
            if (governor.IsUnderHardPressure)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            if (!await ExportGate.WaitAsync(TimeSpan.FromSeconds(5), ct))
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            try
            {
                int days = Math.Clamp(lastDays ?? 90, 1, 3650);
                response.ContentType = "text/csv; charset=utf-8";
                response.Headers.ContentDisposition = $"attachment; filename=\"mostaqlk_snapshots_{days}d.csv\"";

                await using var conn = await dbFactory.OpenReadOnlyConnectionAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"""
                    SELECT project_id, CAST(captured_at AS VARCHAR), minutes_since_publish, status, proposal_count
                    FROM v_all_snapshots
                    WHERE captured_at >= NOW() - INTERVAL {days} DAY
                    ORDER BY project_id, captured_at
                    """;

                // SequentialAccess prevents ADO.NET from buffering wide rows in memory
                await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
                await using var writer = new StreamWriter(
                    response.Body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 65_536, leaveOpen: true);

                await writer.WriteLineAsync("project_id,captured_at_utc,minutes_since_publish,status,proposal_count");

                int rowCount = 0;
                while (await reader.ReadAsync(ct))
                {
                    await writer.WriteAsync(reader.GetInt64(0).ToString(CultureInfo.InvariantCulture));
                    await writer.WriteAsync(',');
                    await WriteCsvFieldAsync(writer, reader.GetString(1));
                    await writer.WriteAsync(',');
                    await writer.WriteAsync(reader.IsDBNull(2) ? "" : reader.GetInt32(2).ToString(CultureInfo.InvariantCulture));
                    await writer.WriteAsync(',');
                    await WriteCsvFieldAsync(writer, reader.GetString(3));
                    await writer.WriteAsync(',');
                    await writer.WriteLineAsync(reader.GetInt32(4).ToString(CultureInfo.InvariantCulture));

                    // Flush every 500 rows to bound user-space buffer and honor client TCP backpressure
                    if (++rowCount % 500 == 0)
                        await writer.FlushAsync(ct);
                }

                await writer.FlushAsync(ct);
                return Results.Empty;
            }
            finally
            {
                ExportGate.Release();
            }
        });

        // PATH B: Out-of-Core DuckDB 2.0 COPY -> 64 KB ArrayPool Stream -> Kernel Page-Cache Eviction
        group.MapGet("/matured-cohort.parquet", async (
            DuckDbConnectionFactory dbFactory,
            CgroupMemoryGovernor governor,
            string dataDir,
            HttpResponse response,
            CancellationToken ct) =>
        {
            if (governor.IsUnderHardPressure)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            if (!await ExportGate.WaitAsync(TimeSpan.FromSeconds(5), ct))
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            string tmpDir = Path.Combine(dataDir, "tmp");
            Directory.CreateDirectory(tmpDir);
            string tempPath = Path.Combine(tmpDir, $"export_{Guid.NewGuid():N}.parquet");

            try
            {
                // 1. DuckDB 2.0 executes vectorized spill-to-disk Parquet write (zero .NET heap allocation)
                await using (var conn = await dbFactory.OpenReadOnlyConnectionAsync(ct))
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = $"""
                        COPY (
                            SELECT * FROM live.projects
                            WHERE CAST(published_at_utc AS TIMESTAMPTZ) <= NOW() - INTERVAL 21 DAY
                        ) TO '{tempPath.Replace("'", "''")}'
                        (FORMAT PARQUET, COMPRESSION ZSTD, ROW_GROUP_SIZE 50000);
                        """;
                    await cmd.ExecuteNonQueryAsync(ct);
                }

                // 2. Stream in fixed 64 KB chunks via ArrayPool (zero LOH allocation)
                await using var fs = new FileStream(
                    tempPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 65_536, FileOptions.Asynchronous | FileOptions.SequentialScan);

                response.ContentType = "application/vnd.apache.parquet";
                response.ContentLength = fs.Length;
                response.Headers.ContentDisposition = "attachment; filename=\"mostaqlk_matured_21d_cohort.parquet\"";

                byte[] chunk = ArrayPool<byte>.Shared.Rent(65_536);
                try
                {
                    int read;
                    while ((read = await fs.ReadAsync(chunk.AsMemory(0, 65_536), ct)) > 0)
                    {
                        await response.Body.WriteAsync(chunk.AsMemory(0, read), ct);
                    }
                    await response.Body.FlushAsync(ct);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(chunk);
                    // 3. Evict 100% of temp file from Linux cgroup page cache before unlinking
                    LinuxPageCacheEvictor.DropHandleCache(fs.SafeFileHandle);
                }

                return Results.Empty;
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                ExportGate.Release();
            }
        });
    }

    private static ValueTask WriteCsvFieldAsync(StreamWriter writer, string? value)
    {
        if (string.IsNullOrEmpty(value)) return ValueTask.CompletedTask;
        if (value.AsSpan().IndexOfAny([',', '"', '\r', '\n']) < 0)
            return new ValueTask(writer.WriteAsync(value));

        return new ValueTask(writer.WriteAsync($"\"{value.Replace("\"", "\"\"")}\""));
    }
}
```

### D. Repository Keyset Pagination Mandate (`ProjectRepository` Audit Finding)

An audit of the existing Desktop repository (`Infrastructure/Database/ProjectRepository.cs`) revealed **4 SQL queries without a `LIMIT` clause** (`SELECT p.project_id, ... FROM projects`). While harmless on a local desktop feed, porting unbounded `SELECT` queries into `MostaqlK.Admin` creates an $O(N)$ memory bomb as the database grows over months.

* **Hard Rule for `MostaqlK.Engine` & `MostaqlK.Admin`:**
  * Every UI table/grid query **must** enforce a mandatory `LIMIT` ($\le 100$ rows per page) using **Keyset Pagination** (`WHERE project_id < @cursorId ORDER BY project_id DESC LIMIT @pageSize`) rather than `OFFSET` or unbounded `ToListAsync()`.
  * Any full-dataset scan is permitted **exclusively** inside: (a) DuckDB analytical aggregations (`GROUP BY` / `MEDIAN` / `QUANTILE_CONT` returning compact summary DTOs), or (b) the streaming export endpoints in Section 4.C.

---

## 5. Layer 5: Autonomous Cgroup Memory Governor

A lightweight `BackgroundService` polls `/sys/fs/cgroup` every 10 seconds and intervenes **before** the Linux kernel OOM killer triggers `SIGKILL`:

```mermaid
stateDiagram-v2
    [*] --> Normal
    Normal --> SoftRelief : cgroup usage >= 75%
    SoftRelief --> Normal : cgroup usage < 70%
    SoftRelief --> HardRelief : cgroup usage >= 88%
    HardRelief --> SoftRelief : cgroup usage < 80%

    state Normal {
        [*] --> DWRR_Nominal
        DWRR_Nominal --> ExportsAllowed
    }
    state SoftRelief {
        [*] --> EvictParquetAndWalPageCache
        EvictParquetAndWalPageCache --> ShrinkSqliteAndFusionCache
        ShrinkSqliteAndFusionCache --> ManagedGen1GC
    }
    state HardRelief {
        [*] --> FreezeLane3AndGateExports
        FreezeLane3AndGateExports --> CompactLOH_And_FullGC
        CompactLOH_And_FullGC --> NativeMallocTrim
    }
```

### C# Cgroup Reader & Tiered Relief (`CgroupMemoryGovernor.cs`)

```csharp
public sealed class CgroupMemoryGovernor(
    AntiStarvationScheduler scheduler,
    IMemoryCache dashboardCache,
    string dataDir,
    ILogger<CgroupMemoryGovernor> logger) : BackgroundService
{
    private const double SoftThreshold = 0.75;
    private const double HardThreshold = 0.88;
    private volatile bool _isUnderHardPressure;

    public bool IsUnderHardPressure => _isUnderHardPressure;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var (usageBytes, cacheBytes, limitBytes) = ReadCgroupV2();
            if (limitBytes <= 0) continue;

            double ratio = (double)usageBytes / limitBytes;

            if (ratio >= HardThreshold)
            {
                _isUnderHardPressure = true;
                logger.LogWarning(
                    "HARD cgroup pressure: {UsageMB:F1} MB / {LimitMB:F1} MB ({Ratio:P1}), PageCache: {CacheMB:F1} MB",
                    usageBytes / 1e6, limitBytes / 1e6, ratio, cacheBytes / 1e6);

                scheduler.FreezeColdLane(TimeSpan.FromMinutes(2));
                EvictDataDirectoryCaches();
                ClearDashboardCache();

                // Compact Large Object Heap + release native glibc arenas (SQLite/DuckDB)
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                LinuxPageCacheEvictor.TrimNativeArenas();
            }
            else if (ratio >= SoftThreshold)
            {
                _isUnderHardPressure = false;
                logger.LogInformation(
                    "SOFT cgroup pressure: {UsageMB:F1} MB / {LimitMB:F1} MB ({Ratio:P1}), PageCache: {CacheMB:F1} MB",
                    usageBytes / 1e6, limitBytes / 1e6, ratio, cacheBytes / 1e6);

                EvictDataDirectoryCaches();
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            }
            else
            {
                _isUnderHardPressure = false;
            }
        }
    }

    private void EvictDataDirectoryCaches()
    {
        foreach (var sub in new[] { "archive", "tmp" })
        {
            var dir = Path.Combine(dataDir, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir))
                LinuxPageCacheEvictor.DropFileCache(file);
        }
        LinuxPageCacheEvictor.DropFileCache(Path.Combine(dataDir, "admin_live.db-wal"));
    }

    private void ClearDashboardCache()
    {
        if (dashboardCache is MemoryCache mc)
            mc.Compact(0.80);
    }

    private static (long Usage, long PageCache, long Limit) ReadCgroupV2()
    {
        const string curPath = "/sys/fs/cgroup/memory.current";
        const string maxPath = "/sys/fs/cgroup/memory.max";
        const string statPath = "/sys/fs/cgroup/memory.stat";

        if (!File.Exists(curPath) || !File.Exists(maxPath)) return (0, 0, 0);

        string maxRaw = File.ReadAllText(maxPath).Trim();
        if (maxRaw == "max" || !long.TryParse(maxRaw, out long limit)) return (0, 0, 0);
        if (!long.TryParse(File.ReadAllText(curPath).Trim(), out long usage)) return (0, 0, 0);

        long fileCache = 0;
        if (File.Exists(statPath))
        {
            foreach (var line in File.ReadLines(statPath))
            {
                if (line.StartsWith("file ", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(5).Trim(), out long val))
                {
                    fileCache = val;
                    break;
                }
            }
        }

        return (usage, fileCache, limit);
    }
}
```

---

## 6. Hardened `Dockerfile` & Container Runtime Configuration

Both the **.NET 10 GC** and **Linux glibc allocator** must be constrained via `ENV` **before** process startup (`mallopt()` in code runs too late after glibc creates multi-thread arenas).

```dockerfile
# Stage 2: Hardened Production Runtime (512 MB - 1 GB Linux Container)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# 1. .NET 10 Container GC Hardening
#    - Disable Server GC (which allocates per-core heaps and breaches 512 MB cgroups)
#    - Maximize memory conservation (0..9)
#    - Cap managed GC heap (leave room for DuckDB 2.0 + SQLite + Linux Page Cache)
#      0xB400000 (~180 MB) on 512 MB hosts; 0x16000000 (~369 MB) on 1 GB hosts
ENV DOTNET_gcServer="0" \
    DOTNET_GCConserveMemory="9" \
    DOTNET_GCHeapHardLimit="0xB400000"

# 2. Native glibc Allocator Governance (protects e_sqlite3 & libduckdb.so native heaps)
#    - Cap arenas to 2 (prevents 8 * N_cpu arena scatter on multi-core cloud hosts)
#    - Keep mmap threshold at 128 KB so large native buffers return immediately via munmap
ENV MALLOC_ARENA_MAX="2" \
    MALLOC_MMAP_THRESHOLD_="131072" \
    MALLOC_TRIM_THRESHOLD_="131072"

# 3. Application Storage & DuckDB 2.0 Extensions
ENV MOSTAQLK_DATA_DIR="/data" \
    DUCKDB_EXTENSION_DIR="/app/duckdb_extensions" \
    ASPNETCORE_ENVIRONMENT="Production"

RUN mkdir -p /data /data/archive /data/tmp /data/keys /app/duckdb_extensions

EXPOSE 8080
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} dotnet MostaqlK.Admin.dll"]
```

---

## 7. Professional Scraper Consistency & Anti-Fragility Standards

Memory stability alone is not enough—a professional market-intelligence scraper must also guarantee **data consistency, polite HTTP behavior, and crash-safe recovery**:

| Reliability Pillar | Operational Standard in `MostaqlK.Admin` |
| :--- | :--- |
| **Crash-Safe Leasing** | Workers claim due projects via atomic `UPDATE ... SET lease_until_utc = +2m RETURNING ...`. If a container crashes mid-fetch, the row automatically becomes claimable 2 minutes later—zero lost or stuck projects. |
| **Skip-to-Now Recovery** | After redeploys or outages, missed polling intervals are never replayed as backlog debt. Each overdue project gets 1 immediate check and recalculates `next_recheck_at_utc` from `Now`. |
| **Idempotent Writes** | `projects` uses `ON CONFLICT(project_id) DO UPDATE`, `project_bids` enforces `UNIQUE(project_id, freelancer_id)`, and `skills` enforces `UNIQUE(name_normalized)`. Re-processing the same page twice produces zero duplicate rows. |
| **Dual-Parser Drift Guard** | Every detail page cross-validates `StructuralExtractor` against `InferenceEngine` and logs field-level mismatches into DuckDB 2.0's `VARIANT` table (`admin.telemetry.parser_events`), triggering a UI alert if any field's fallback rate exceeds $5\%$. |
| **Zero-Lock Graceful Shutdown** | On `SIGTERM`, `PipelineBackgroundHost.StopAsync` cancels new fetches, waits up to $15\text{s}$ for in-flight workers to commit, deletes any orphaned `/data/tmp/export_*.parquet` files, runs `CHECKPOINT` on `analytics.duckdb`, runs `PRAGMA wal_checkpoint(TRUNCATE)` on `admin_live.db`, and evicts file caches before exit. |
| **Disk Quota Guard** | `HealthAndDiskGuardJob` checks `/data` every 30 minutes (and sweeps stale `/data/tmp` files older than 1 hour). Above $80\%$ volume usage, it triggers `ParquetArchiveJob` early and invokes `DropFileCache()` before unlinking rotated files. |
| **Polite Anti-Ban Hygiene** | Steady cap $\le 28\text{ RPM}$, $\le 4$ concurrent workers, $\ge 1.5\text{s}$ spacing, $\pm 10\%$ randomized jitter, and automatic $50\%$ RPM halving + 10-minute Lane 3 freeze on any HTTP `429` / `403`. |

---

## 8. The 5-Stage Diagnostic Audit & Verification Protocol

Before declaring the production scraper ready—or whenever diagnosing memory growth—follow the mandatory 5-stage verification lifecycle:

```text
[Stage 1: Deep Static Codebase Scan]
              │
              ▼
[Stage 2: 3-Tier Dynamic Stress Tests] (Micro-Probe -> Pipeline + Export Soak -> Long-Horizon Sawtooth)
              │
              ▼
[Stage 3: Evidence-Based Audit Report & Hypothesis Scoring]
              │
              ▼
[Stage 4: Surgical Root-Cause Remediation]
              │
              ▼
[Stage 5: Post-Fix Telemetry Verification & Permanent CI Relative Assertions]
```

### Stage 1: Static Codebase Scan Checklist (Pre-Deploy Gate)

Audit `MostaqlK.Engine` and `MostaqlK.Admin` for all **eight** hazard classes:

1. **Queue Bounds:** Are all `Channel<T>` / queues bounded by **byte budget** (`ByteBudgetedChannel<T>`) rather than raw item counts?
2. **Ingest I/O Materialization:** Are there any calls to `ReadAsStringAsync()` (without a byte cap) or `File.ReadAllBytes()`?
3. **Egress / Export Materialization:** Do all CSV/NDJSON exports stream row-by-row via `CommandBehavior.SequentialAccess` + `64 KB` `StreamWriter`, and do all Parquet exports use DuckDB `COPY` + `64 KB` `ArrayPool<byte>` streaming + `DropHandleCache()`? Are zero exports routed through Blazor SignalR `JSInterop`?
4. **Unbounded Queries:** Do all repository `SELECT` queries for UI lists enforce a mandatory `LIMIT` with Keyset Pagination (fixing the 4 legacy unbounded queries from `ProjectRepository.cs`)?
5. **Unbounded Collections:** Are there any static/singleton `List<T>`, `Dictionary<K,V>`, or `ConcurrentBag<T>` instances (e.g., notification histories, telemetry buffers, or `InFlightTracker`) missing a hard eviction cap?
6. **Scoped Teardown:** Are all `HttpResponseMessage`, `Stream`, `SqliteConnection`, `DuckDBConnection`, and `DbDataReader` instances wrapped in deterministic `using` / `await using` blocks?
7. **Runtime Config:** Does the `Dockerfile` declare `DOTNET_gcServer=0`, `DOTNET_GCHeapHardLimit`, and `MALLOC_ARENA_MAX=2`?
8. **Cache Eviction:** Are Parquet archives, temp exports, and SQLite WAL checkpoints followed by `fdatasync()` + `posix_fadvise(POSIX_FADV_DONTNEED)`?

### Stage 2: 3-Tier Dynamic Stress Testing Protocol

| Tier | Duration | Workload | Pass Criterion |
| :--- | :--- | :--- | :--- |
| **Tier 1: Micro-Probe (Ingest + Export)** | $10\text{–}30\text{s}$ | Synthetic $N = 500$ vs. $4N = 2{,}000$ parses **and** $N = 25\text{k}$ vs. $4N = 100\text{k}$ row CSV/Parquet streaming exports | **Relative Scaling Invariant:** $\dfrac{\text{PeakMemory}(4N)}{\text{PeakMemory}(N)} < 1.30$ for both ingest and export |
| **Tier 2: Pipeline + Export Soak** | $5\text{–}10\text{ min}$ | 4 workers, variable mock HTML payloads ($5\text{ KB}$ to $1.5\text{ MB}$), live DuckDB queries, and concurrent $100\text{k}$-row CSV/Parquet downloads (including a slow throttled client at $50\text{ KB/s}$) inside `--memory=512m --memory-swap=512m` | `memory.current` stays $< 75\%$ ($< 384\text{ MB}$); `memory.stat: file` drops immediately after export/archival; second concurrent export returns `429` cleanly |
| **Tier 3: Long-Horizon Soak** | $1\text{–}4\text{ hours}$ | Simulated 365-day DWRR run at accelerated clock with 40% ghost projects + periodic `429` injections + hourly exports | Stable **sawtooth profile** returning to baseline after every maintenance cycle; **zero** monotonic RSS, FD, or `/data/tmp` orphan drift |

### Stage 5: Permanent CI Relative Assertions (xUnit Template)

Avoid brittle absolute megabyte assertions (`Assert.True(peakMb < 250)`) that break across OS versions and CI runners. Assert the **Relative Scaling Invariant** ($N$ vs. $4N$) for **both ingestion and streaming export**:

```csharp
public sealed class ScraperMemoryInvarianceTests
{
    [Fact]
    public async Task Ingestion_MemoryResidency_RemainsInvariantUnder4xWorkload()
    {
        await RunSyntheticScrapeBatchAsync(itemCount: 100); // Warmup JIT & static regexes

        double deltaN = await MeasurePeakDeltaMbAsync(() => RunSyntheticScrapeBatchAsync(itemCount: 500));
        double delta4N = await MeasurePeakDeltaMbAsync(() => RunSyntheticScrapeBatchAsync(itemCount: 2_000));

        double growthRatio = delta4N / Math.Max(1.0, deltaN);

        Assert.True(
            growthRatio < 1.30,
            $"O(N) ingestion memory leak! 4x workload caused {growthRatio:F2}x memory delta " +
            $"(N={deltaN:F1} MB, 4N={delta4N:F1} MB).");
    }

    [Fact]
    public async Task StreamingCsvExport_MemoryResidency_RemainsInvariantUnder4xRowCount()
    {
        await StreamSyntheticCsvToNullAsync(rowCount: 2_000); // Warmup

        double deltaN = await MeasurePeakDeltaMbAsync(() => StreamSyntheticCsvToNullAsync(rowCount: 25_000));
        double delta4N = await MeasurePeakDeltaMbAsync(() => StreamSyntheticCsvToNullAsync(rowCount: 100_000));

        double growthRatio = delta4N / Math.Max(1.0, deltaN);

        Assert.True(
            growthRatio < 1.30,
            $"O(N) export memory materialization detected! 4x rows caused {growthRatio:F2}x memory delta " +
            $"(25k={deltaN:F1} MB, 100k={delta4N:F1} MB).");
    }

    private static async Task<double> MeasurePeakDeltaMbAsync(Func<Task> workload)
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        long startBytes = Process.GetCurrentProcess().WorkingSet64;
        long peakBytes = startBytes;

        using var cts = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                long current = Process.GetCurrentProcess().WorkingSet64;
                if (current > peakBytes) peakBytes = current;
                await Task.Delay(25, cts.Token).ConfigureAwait(false);
            }
        });

        await workload();
        await cts.CancelAsync();
        try { await sampler; } catch (OperationCanceledException) { }

        return (peakBytes - startBytes) / (1024.0 * 1024.0);
    }
}
```

---

## 9. Production Memory Triage Playbook

When container memory climbs unexpectedly on Render or Railway, diagnose the exact root-cause layer in under 2 minutes using this decision tree:

```mermaid
graph TD
    Alert[Container Memory Alert >= 75%] --> ReadCg[Inspect /sys/fs/cgroup/memory.current vs memory.stat]
    ReadCg --> CheckFile{Is memory.stat 'file' cache > 40%?}
    CheckFile -->|Yes| FixCache[Page-Cache Trapping:<br/>Missing fdatasync + posix_fadvise on Parquet/Exports,<br/>uncheckpointed SQLite WAL, or unrotated logs]
    CheckFile -->|No| CheckDotnet{Is dotnet-counters GC Heap > 60% of RSS?}
    CheckDotnet -->|Yes| CheckGC{Does Full Compacting GC drop RSS?}
    CheckGC -->|Yes| FixLOH[LOH Fragmentation or High Gen2 Churn:<br/>Check HtmlDocument lifetimes, ArrayPool usage,<br/>or MemoryStream inside export endpoints]
    CheckGC -->|No| FixLeak[Managed Live Reference Leak:<br/>ToListAsync on unbounded query, Blazor event not unsubscribed<br/>in Dispose, or uncapped FusionCache]
    CheckDotnet -->|No| CheckTrim{Does malloc_trim 0 drop RSS?}
    CheckTrim -->|Yes| FixGlibc[Native glibc Arena Fragmentation:<br/>Verify MALLOC_ARENA_MAX=2 in Dockerfile ENV]
    CheckTrim -->|No| FixNative[Native Off-Heap Pressure:<br/>Lower DuckDB memory_limit or SQLite cache_size<br/>& audit unclosed native connections]
```

### Quick-Reference Production Failure Modes

| Symptom | Root Cause | Immediate Hardened Fix |
| :--- | :--- | :--- |
| **Sudden vertical spike to `SIGKILL` when clicking Export** | Materializing full query via `ToListAsync()` / `MemoryStream` or sending blobs over Blazor SignalR `JSInterop` | Route downloads to Minimal API `/api/admin/export/*` using `CommandBehavior.SequentialAccess` + `64 KB` buffers (Path A) or DuckDB `COPY` + `ArrayPool` + `DropHandleCache()` (Path B). |
| **Memory climbs after Parquet export and never drops** | Linux kernel retains temp export file in cgroup page cache even after `File.Delete()` | Call `LinuxPageCacheEvictor.DropHandleCache(fs.SafeFileHandle)` (`fdatasync` + `POSIX_FADV_DONTNEED`) immediately before closing and deleting the temp file. |
| **Staircase memory growth per dashboard visitor** | Blazor component subscribed to `PollService.StatusChanged` / `WebNotificationSender` without unsubscribing in `Dispose()` | Implement `IDisposable` on every subscribed `.razor` component and detach all event handlers. |
| **Container OOM while `.NET GC Heap` is `< 100 MB`** | DuckDB 2.0 default `memory_limit` (80% of host RAM) or un-evicted Linux page cache from WAL/Parquet | Enforce `SET memory_limit='128MB'` (512 MB host) and verify `CgroupMemoryGovernor` is registered. |
| **SocketException / port exhaustion after 12+ hours** | Creating new `HttpClient` instances inside workers or failing to dispose `HttpResponseMessage` | Single `SocketsHttpHandler` with `PooledConnectionLifetime = 15m` and `using var response`. |
| **Slow monotonic drift over days** | `admin_live.db-wal` growing indefinitely due to an unclosed `READ_ONLY` reader blocking checkpointing | Close DuckDB/SQLite read connections deterministically (`await using`) and run `PRAGMA wal_checkpoint(TRUNCATE)` every 6h. |