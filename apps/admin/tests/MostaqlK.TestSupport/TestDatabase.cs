using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport;

/// <summary>
/// Fresh migrated SQLite database per instance — the Ring-2/Ring-3 fixture.
/// Applies the real schema modules (same <see cref="SqliteConnectionFactory"/>
/// + <see cref="ISchemaModule"/> path the apps use), so tests exercise the
/// actual DDL, triggers, and constraints rather than a hand-built shadow schema.
/// Dispose deletes the temp directory.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    private readonly string _directory;

    private TestDatabase(string directory, SqliteConnectionFactory factory, string databasePath)
    {
        _directory = directory;
        Factory = factory;
        DatabasePath = databasePath;
    }

    /// <summary>Connection factory pointed at the temp database file.</summary>
    public SqliteConnectionFactory Factory { get; }

    /// <summary>Absolute path of the temp database file (for diagnostics).</summary>
    public string DatabasePath { get; }

    /// <summary>Core schema only (projects/assets/owners — engine-tier tests).</summary>
    public static TestDatabase Core() => Create([new CoreSchemaModule()]);

    /// <summary>
    /// Full admin schema: core + ingestion + analytics modules — the same set
    /// <c>AdminDatabaseMigrator</c> applies in the running app.
    /// </summary>
    public static TestDatabase Admin() => Create(
    [
        new CoreSchemaModule(),
        new AdminIngestionSchemaModule(),
        new AdminAnalyticsSchemaModule(),
    ]);

    /// <summary>Custom module set (e.g. single-module migration tests).</summary>
    public static TestDatabase Create(IReadOnlyList<ISchemaModule> modules)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-testdb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "test.db");
        var factory = new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(databasePath)),
            ensureSchema: false);
        using var connection = factory.CreateConnection();
        SqliteConnectionFactory.EnsureSchema(connection, modules);
        return new TestDatabase(directory, factory, databasePath);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leaked pooled connection can hold the file briefly on Windows;
            // temp-dir cleanup is best-effort and never fails the test run.
        }
        catch (UnauthorizedAccessException)
        {
            // Same Windows file-lock race as IOException above.
        }
    }
}
