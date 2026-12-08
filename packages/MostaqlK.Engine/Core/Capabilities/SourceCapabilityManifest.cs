using MostaqlK.Core.Conventions;
using MostaqlK.Core.Types.Shapes;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Immutable per-source capability manifest indexed by <see cref="CapabilityId"/> and
/// canonical <see cref="SchemaColumnRef"/> coordinates.
/// </summary>
public sealed class SourceCapabilityManifest
{
    private readonly IReadOnlyDictionary<CapabilityId, CapabilityDeclaration> _byId;
    private readonly IReadOnlyDictionary<SchemaColumnRef, CapabilityDeclaration> _byColumn;

    /// <summary>Empty manifest declaring no capabilities.</summary>
    public static SourceCapabilityManifest Empty { get; } = new([]);

    /// <summary>
    /// Initializes an immutable manifest from <paramref name="declarations"/>.
    /// Throws <see cref="ArgumentException"/> when duplicate capability ids or schema column keys are present.
    /// </summary>
    public SourceCapabilityManifest(IEnumerable<CapabilityDeclaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);

        var list = new List<CapabilityDeclaration>();
        var byId = new Dictionary<CapabilityId, CapabilityDeclaration>();
        var byColumn = new Dictionary<SchemaColumnRef, CapabilityDeclaration>();
        var exclusive = new List<CapabilityDeclaration>();
        var unsupported = new List<CapabilityDeclaration>();

        foreach (CapabilityDeclaration declaration in declarations)
        {
            ArgumentNullException.ThrowIfNull(declaration);

            if (!byId.TryAdd(declaration.Id, declaration))
            {
                throw new ArgumentException(
                    $"Duplicate capability declaration '{declaration.Id}'.",
                    nameof(declarations));
            }

            SchemaColumnRef? columnKey = declaration.ColumnRef;
            if (columnKey is null
                && !Presence.IsBlank(declaration.SchemaTable)
                && !Presence.IsBlank(declaration.SchemaColumn))
            {
                columnKey = new SchemaColumnRef(declaration.SchemaTable, declaration.SchemaColumn);
            }

            if (columnKey is { } key && !byColumn.TryAdd(key, declaration))
            {
                throw new ArgumentException(
                    $"Duplicate schema column mapping '{key}'.",
                    nameof(declarations));
            }

            list.Add(declaration);

            if (declaration.Availability == CapabilityAvailability.Exclusive)
            {
                exclusive.Add(declaration);
            }
            else if (declaration.Availability == CapabilityAvailability.Unsupported)
            {
                unsupported.Add(declaration);
            }
        }

        Declarations = list.AsReadOnly();
        _byId = byId;
        _byColumn = byColumn;
        ExclusiveDeclarations = exclusive.AsReadOnly();
        UnsupportedDeclarations = unsupported.AsReadOnly();
    }

    /// <summary>All declared capabilities on this source, in declaration order.</summary>
    public IReadOnlyList<CapabilityDeclaration> Declarations { get; }

    /// <summary>Capabilities marked <see cref="CapabilityAvailability.Exclusive"/> on this source.</summary>
    public IReadOnlyList<CapabilityDeclaration> ExclusiveDeclarations { get; }

    /// <summary>Capabilities marked <see cref="CapabilityAvailability.Unsupported"/> on this source.</summary>
    public IReadOnlyList<CapabilityDeclaration> UnsupportedDeclarations { get; }

    /// <summary>Finds a declaration by <paramref name="id"/>, or returns <see langword="null"/> if undeclared.</summary>
    public CapabilityDeclaration? Find(CapabilityId id) =>
        _byId.GetValueOrDefault(id);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="id"/> is declared with
    /// <see cref="CapabilityAvailability.Public"/>, <see cref="CapabilityAvailability.AuthenticatedOnly"/>,
    /// or <see cref="CapabilityAvailability.Exclusive"/>.
    /// </summary>
    public bool IsSupported(CapabilityId id) =>
        Find(id) is { } declaration && IsSupportedAvailability(declaration.Availability);

    /// <summary>
    /// Resolves a capability declaration mapped to <paramref name="columnRef"/>.
    /// </summary>
    public bool TryGetForColumn(SchemaColumnRef columnRef, out CapabilityDeclaration? declaration)
    {
        if (Presence.IsBlank(columnRef.Table) || Presence.IsBlank(columnRef.Column))
        {
            declaration = null;
            return false;
        }

        return _byColumn.TryGetValue(columnRef, out declaration);
    }

    /// <summary>
    /// Resolves a capability declaration mapped to <paramref name="schemaTable"/> and
    /// <paramref name="schemaColumn"/> (normalized via <see cref="SchemaColumnRef"/>).
    /// </summary>
    public bool TryGetForColumn(string schemaTable, string schemaColumn, out CapabilityDeclaration? declaration)
    {
        if (!SchemaColumnRef.TryCreate(schemaTable, schemaColumn, out SchemaColumnRef columnRef))
        {
            declaration = null;
            return false;
        }

        return TryGetForColumn(columnRef, out declaration);
    }

    internal static bool IsSupportedAvailability(CapabilityAvailability availability) =>
        availability is CapabilityAvailability.Public
            or CapabilityAvailability.AuthenticatedOnly
            or CapabilityAvailability.Exclusive;
}
