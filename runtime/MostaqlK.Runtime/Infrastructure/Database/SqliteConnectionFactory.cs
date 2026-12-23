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

    private readonly string _connectionString;
    private static readonly Lock SchemaGate = new();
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
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath.Primitive.Value }.ToString();
        _ensureSchema = ensureSchema;
        _schemaModules = schemaModules is null
            ? [new CoreSchemaModule()]
            : schemaModules.ToArray();
    }

    /// <summary>
    /// Opens a new connection to the local database, applying uniform SQLite PRAGMAs
    /// and ensuring registered schema modules are migrated when enabled.
    /// </summary>
    public SqliteConnection CreateConnection()
    {
#if DEBUG
        ApplyDebugLatencyPoison();
#endif

        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using (SqliteCommand pragmaCommand = connection.CreateCommand())
        {
            pragmaCommand.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA busy_timeout = 5000;
                PRAGMA foreign_keys = ON;
                PRAGMA synchronous = NORMAL;
                """;
            pragmaCommand.ExecuteNonQuery();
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
