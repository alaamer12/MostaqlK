using Microsoft.Data.Sqlite;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class SchemaModuleTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "mostaqlk-schema-tests-" + Guid.NewGuid().ToString("N"));

    public SchemaModuleTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class TestExtensionModule(
        SchemaModuleId moduleId,
        IReadOnlyList<SchemaModuleId> dependsOn,
        IReadOnlyList<SchemaMigration> migrations) : ISchemaModule
    {
        public SchemaModuleId ModuleId => moduleId;

        public PositiveInt CurrentVersion => PositiveInt.From(PlainInt.From(migrations.Count == 0 ? 1 : migrations.Max(m => m.Version.Value)));

        public IReadOnlyList<SchemaModuleId> DependsOn => dependsOn;

        public IReadOnlyList<SchemaMigration> Migrations => migrations;
    }

    [Fact]
    public void Fresh_database_with_core_and_extension_module_applies_in_dependency_order_and_enables_fk()
    {
        string dbPath = Path.Combine(_tempDir, "ext.db");
        var ext = new TestExtensionModule(
            SchemaModuleId.From(PlainString.From("test.sidecar")),
            [CoreSchemaCatalog.CoreModuleId],
            [
                new SchemaMigration(
                    PositiveInt.From(PlainInt.From(1)),
                    NonEmptyString.From(PlainString.From("create_sidecar")),
                    NonEmptyString.From(PlainString.From("""
                    CREATE TABLE IF NOT EXISTS test_project_sidecar (
                        source_id TEXT NOT NULL,
                        site_project_id INTEGER NOT NULL,
                        note TEXT,
                        PRIMARY KEY (source_id, site_project_id),
                        FOREIGN KEY (source_id, site_project_id)
                            REFERENCES projects(source_id, site_project_id)
                    );
                    """)),
                    EmbeddedSqlLoader.ComputeChecksum(PlainString.From("v1"))),
            ]);

        // Register extension BEFORE core to prove topological sort orders Core first.
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)), ensureSchema: true, [ext, new CoreSchemaModule()]);
        using SqliteConnection connection = factory.CreateConnection();

        using SqliteCommand fkCmd = connection.CreateCommand();
        fkCmd.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, (long)fkCmd.ExecuteScalar()!);

        using SqliteCommand countCmd = connection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM schema_module_migrations WHERE module_id = 'test.sidecar' AND version = 1;";
        Assert.Equal(1L, (long)countCmd.ExecuteScalar()!);

        // Foreign key to projects(source_id, site_project_id) must be enforced.
        using SqliteCommand badInsert = connection.CreateCommand();
        badInsert.CommandText = "INSERT INTO test_project_sidecar (source_id, site_project_id, note) VALUES ('mostaql', 999999, 'orphan');";
        Assert.Throws<SqliteException>(() => badInsert.ExecuteNonQuery());
    }

    [Fact]
    public void Topological_sort_fails_fast_on_cycle_or_missing_dependency()
    {
        var a = new TestExtensionModule(SchemaModuleId.From(PlainString.From("mod.a")), [SchemaModuleId.From(PlainString.From("mod.b"))], []);
        var b = new TestExtensionModule(SchemaModuleId.From(PlainString.From("mod.b")), [SchemaModuleId.From(PlainString.From("mod.a"))], []);
        Assert.Throws<InvalidOperationException>(() => SchemaMigrationRunner.TopologicalSort([a, b]));

        var orphan = new TestExtensionModule(SchemaModuleId.From(PlainString.From("mod.orphan")), [SchemaModuleId.From(PlainString.From("missing.dep"))], []);
        Assert.Throws<InvalidOperationException>(() => SchemaMigrationRunner.TopologicalSort([orphan]));
    }
}
