namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Represents a single versioned SQL migration step belonging to an <see cref="ISchemaModule"/>.
/// </summary>
public sealed record SchemaMigration(
    int Version,
    string Name,
    string Sql,
    string Checksum);
