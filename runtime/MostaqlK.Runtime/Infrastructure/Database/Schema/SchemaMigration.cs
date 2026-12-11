using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Represents a single versioned SQL migration step belonging to an <see cref="ISchemaModule"/>.
/// </summary>
public sealed record SchemaMigration(
    PositiveInt Version,
    NonEmptyString Name,
    NonEmptyString Sql,
    Sha256Hex Checksum);
