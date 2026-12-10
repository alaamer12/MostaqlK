using MostaqlK.Types.Brands;

namespace MostaqlK.Types.Shapes;

/// <summary>
/// Tier 3 validated reference to a SQLite/DuckDB schema table and column
/// (<c>"{Table}.{Column}"</c>), composed strictly from Tier 2 <see cref="TableName"/>
/// and <see cref="ColumnName"/> brands.
/// </summary>
public readonly record struct SchemaColumnRef(TableName Table, ColumnName Column)
{
    /// <summary>Returns <c>"{Table}.{Column}"</c>, or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() =>
        Table == default || Column == default
            ? string.Empty
            : $"{Table}.{Column}";
}
