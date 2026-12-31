using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Utilities;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Creates configured, already-open <see cref="SqliteConnection"/> instances pointing at the
/// app's local database file under app data, ensuring registered <see cref="ISchemaModule"/>
/// migrations have been applied via <see cref="SchemaMigrationRunner"/>.
/// </summary>
public sealed class SqliteConnectionFactory
{
    public const int CurrentSchemaVersion = CoreSchemaModule.SchemaVersion;

    private static readonly StringComparer PathComparer =
        Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, SqliteWriteBarrier> WriteBarriers = new(PathComparer);
    private static readonly ConcurrentDictionary<string, bool> InitializedWalPaths = new(PathComparer);
    private static readonly Lock WalInitGate = new();
    private static readonly Lock SchemaGate = new();

    private readonly string _connectionString;
    private readonly string _canonicalDbPath;
    private readonly bool _ensureSchema;
    private readonly IReadOnlyList<ISchemaModule> _schemaModules;
    private bool _schemaVerified;

#if DEBUG
    /// <summary>
    /// DEBUG-only: when <c>MOSTAQLK_DB_LATENCY</c> is set and the host mode
    /// permits dev shortcuts, randomly pause the calling thread before every
    /// connection/command to expose accidental UI-thread DB coupling.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void ApplyDebugLatencyPoison()
    {
        if (!MostaqlK.Core.Environment.ProcessEnvironment.IsSet(MostaqlK.Core.Environment.EnvironmentVariableNames.SharedDbLatency)
            || !MostaqlK.Core.Environment.EnvironmentShorthands.CanUseDevShortcuts())
        {
            return;
        }

#pragma warning disable SCS0005 // DEBUG-only latency injection; randomness carries no security weight.
        int delayMs = Random.Shared.Next(100) < 5
            ? Random.Shared.Next(800, 1200)
            : Random.Shared.Next(0, 300);
#pragma warning restore SCS0005

        if (delayMs > 0)
        {
            System.Diagnostics.Debug.WriteLine($"[MOSTAQLK_DB_LATENCY] injected {delayMs}ms before DB command");
#pragma warning disable VSTHRD002 // Debug-only latency injection runs synchronously by design.
            Task.Delay(delayMs).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        }
    }
#endif

    /// <summary>
    /// Creates the factory for the app's primary database under <paramref name="dataDirectory"/>,
    /// resolving the schema-versioned file name (<c>mostaqlk.sv{CurrentSchemaVersion}.db</c>)
    /// and adopting a compatible existing database file when present. Builds with different
    /// schema versions therefore never share - or destroy - each other's database.
    /// </summary>
    public static SqliteConnectionFactory ForApplicationDatabase(string dataDirectory)
    {
        var path = SchemaVersionedDatabasePath.Resolve(dataDirectory, CurrentSchemaVersion);
        return new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(path)));
    }

    public SqliteConnectionFactory(
        FilePathBrand dbPath,
        bool ensureSchema = true,
        IEnumerable<ISchemaModule>? schemaModules = null)
    {
        _canonicalDbPath = ResolveCanonicalPath(dbPath.Primitive.Value);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath.Primitive.Value }.ToString();
        _ensureSchema = ensureSchema;
        _schemaModules = schemaModules is null
            ? [new CoreSchemaModule()]
            : schemaModules.ToArray();
    }

    /// <summary>
    /// Returns the process-wide single-writer <see cref="SqliteWriteBarrier"/> for this
    /// factory's canonical database file path.
    /// </summary>
    public SqliteWriteBarrier GetWriteBarrier(
        int maxBatchSize = 32,
        int flushWindowMs = 25,
        TimeProvider? timeProvider = null) =>
        WriteBarriers.GetOrAdd(
            _canonicalDbPath,
            _ => new SqliteWriteBarrier(this, maxBatchSize, flushWindowMs, timeProvider));

    private static string ResolveCanonicalPath(string rawPath)
    {
        if (string.Equals(rawPath, ":memory:", StringComparison.OrdinalIgnoreCase)
            || rawPath.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return rawPath;
        }

        return Path.GetFullPath(rawPath);
    }

    /// <summary>
    /// Opens a new connection to the local database, applying <c>busy_timeout</c> and
    /// <c>foreign_keys</c> first on every connection, applying WAL PRAGMAs once per canonical
    /// DB path, and ensuring registered schema modules are migrated when enabled.
    /// </summary>
    public SqliteConnection CreateConnection()
    {
#if DEBUG
        ApplyDebugLatencyPoison();
#endif

        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        // busy_timeout MUST execute before WAL mode negotiation so concurrent openers wait
        // rather than failing immediately with SQLITE_BUSY.
        using (SqliteCommand perConnectionPragma = connection.CreateCommand())
        {
            perConnectionPragma.CommandText = """
                PRAGMA busy_timeout = 5000;
                PRAGMA foreign_keys = ON;
                PRAGMA synchronous = NORMAL;
                """;
            perConnectionPragma.ExecuteNonQuery();
        }

        if (!InitializedWalPaths.ContainsKey(_canonicalDbPath))
        {
            lock (WalInitGate)
            {
                if (!InitializedWalPaths.ContainsKey(_canonicalDbPath))
                {
                    using (SqliteCommand walPragma = connection.CreateCommand())
                    {
                        walPragma.CommandText = """
                            PRAGMA journal_mode = WAL;
                            PRAGMA wal_autocheckpoint = 4000;
                            """;
                        walPragma.ExecuteNonQuery();
                    }

                    InitializedWalPaths[_canonicalDbPath] = true;
                }
            }
        }

        RegisterFtsFunctions(connection);

        if (_ensureSchema)
        {
            lock (SchemaGate)
            {
                if (!_schemaVerified)
                {
                    EnsureSchema(connection, _schemaModules);
                    _schemaVerified = true;
                }
            }
        }

        return connection;
    }

    public static void EnsureSchema(
        SqliteConnection connection,
        IReadOnlyList<ISchemaModule>? schemaModules = null)
    {
        lock (SchemaGate)
        {
            // The FTS backfill inside migrations references fts_normalize(), so direct
            // EnsureSchema callers (migrations, parity gates) need the function too —
            // registration is idempotent (last registration wins).
            RegisterFtsFunctions(connection);

            IReadOnlyList<ISchemaModule> modules = schemaModules is { Count: > 0 }
                ? schemaModules
                : [new CoreSchemaModule()];
            SchemaMigrationRunner.ApplyAll(connection, modules);
        }
    }

    /// <summary>
    /// SQLite scalar used by every <c>projects_fts</c> write: strips Arabic harakat/tatweel so
    /// diacritic-bearing source text matches plain queries (unicode61's remove_diacritics only
    /// covers Latin). Kept symmetric with <see cref="FtsQueryService"/>, which normalizes query
    /// terms through the same <see cref="StringNormalization.StripDiacritics"/>.
    /// </summary>
    private static void RegisterFtsFunctions(SqliteConnection connection)
    {
        connection.CreateFunction("fts_normalize", static (string? value) =>
            value is null ? null : StringNormalization.StripDiacritics(PlainString.From(value)).Value);
    }
}
