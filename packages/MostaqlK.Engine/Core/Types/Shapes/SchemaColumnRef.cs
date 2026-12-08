using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Shapes;

/// <summary>
/// Validated reference to a SQLite schema table and column (<c>"{Table}.{Column}"</c>).
/// </summary>
public readonly partial record struct SchemaColumnRef
{
    [GeneratedRegex(@"^[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();

    /// <summary>The normalized SQLite table identifier.</summary>
    public string Table { get; }

    /// <summary>The normalized SQLite column identifier.</summary>
    public string Column { get; }

    /// <summary>
    /// Initializes a <see cref="SchemaColumnRef"/> validating that <paramref name="table"/> and
    /// <paramref name="column"/> are non-blank valid SQLite snake_case identifiers.
    /// </summary>
    public SchemaColumnRef(string table, string column)
    {
        if (Presence.IsBlank(table))
        {
            throw new ArgumentException("Schema table name must be non-blank.", nameof(table));
        }

        string normalizedTable = TextNormalization.CanonicalKey(table);
        if (!IdentifierPattern().IsMatch(normalizedTable))
        {
            throw new ArgumentException($"Invalid SQLite table identifier '{table}'.", nameof(table));
        }

        if (Presence.IsBlank(column))
        {
            throw new ArgumentException("Schema column name must be non-blank.", nameof(column));
        }

        string normalizedColumn = TextNormalization.CanonicalKey(column);
        if (!IdentifierPattern().IsMatch(normalizedColumn))
        {
            throw new ArgumentException($"Invalid SQLite column identifier '{column}'.", nameof(column));
        }

        Table = normalizedTable;
        Column = normalizedColumn;
    }

    /// <summary>
    /// Attempts to construct a validated <see cref="SchemaColumnRef"/> from
    /// <paramref name="table"/> and <paramref name="column"/>.
    /// </summary>
    public static bool TryCreate(string? table, string? column, out SchemaColumnRef columnRef)
    {
        if (Presence.IsBlank(table) || Presence.IsBlank(column))
        {
            columnRef = default;
            return false;
        }

        string normalizedTable = TextNormalization.CanonicalKey(table);
        string normalizedColumn = TextNormalization.CanonicalKey(column);
        if (!IdentifierPattern().IsMatch(normalizedTable) || !IdentifierPattern().IsMatch(normalizedColumn))
        {
            columnRef = default;
            return false;
        }

        columnRef = new SchemaColumnRef(normalizedTable, normalizedColumn);
        return true;
    }

    /// <summary>Returns <c>"{Table}.{Column}"</c>, or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() =>
        Presence.IsBlank(Table) || Presence.IsBlank(Column)
            ? string.Empty
            : $"{Table}.{Column}";
}
