using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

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

            if (declaration.ColumnRef is { } key && !byColumn.TryAdd(key, declaration))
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
    /// Resolves <paramref name="id"/> through the ancestor walk: exact declaration wins; otherwise
    /// the nearest declared ancestor supplies the verdict (an <see cref="CapabilityAvailability.Unsupported"/>
    /// ancestor is a restrictive ceiling — descendants inherit it unless an intermediate node
    /// explicitly overrides). Undeclared everywhere resolves fail-closed to
    /// <see cref="CapabilityAvailability.Unsupported"/> (FC-001 baseline).
    /// </summary>
    public CapabilityResolution Resolve(CapabilityId id)
    {
        if (id == default)
        {
            throw new ArgumentException("CapabilityId must be initialized.", nameof(id));
        }

        if (_byId.TryGetValue(id, out CapabilityDeclaration? exact))
        {
            return new CapabilityResolution(
                id,
                exact.Availability,
                exact,
                id,
                IsExactMatch: PlainBool.True,
                IsInherited: PlainBool.False);
        }

        for (CapabilityId? ancestor = id.Parent; ancestor is { } node; ancestor = node.Parent)
        {
            if (_byId.TryGetValue(node, out CapabilityDeclaration? inherited))
            {
                return new CapabilityResolution(
                    id,
                    inherited.Availability,
                    inherited,
                    node,
                    IsExactMatch: PlainBool.False,
                    IsInherited: PlainBool.True);
            }
        }

        return new CapabilityResolution(
            id,
            CapabilityAvailability.Unsupported,
            Declaration: null,
            ResolvedFromId: null,
            IsExactMatch: PlainBool.False,
            IsInherited: PlainBool.False);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="id"/> resolves (exact or inherited) to a
    /// supported availability via <see cref="Resolve"/>.
    /// </summary>
    public PlainBool IsSupported(CapabilityId id) =>
        PlainBool.From(Resolve(id).IsSupported.Value);

    /// <summary>
    /// Resolves a capability declaration mapped to <paramref name="columnRef"/>.
    /// </summary>
    public PlainBool TryGetForColumn(SchemaColumnRef columnRef, out CapabilityDeclaration? declaration)
    {
        if (columnRef.Table == default || columnRef.Column == default)
        {
            declaration = null;
            return PlainBool.False;
        }

        return PlainBool.From(_byColumn.TryGetValue(columnRef, out declaration));
    }

    internal static PlainBool IsSupportedAvailability(CapabilityAvailability availability) =>
        PlainBool.From(availability is CapabilityAvailability.Public
            or CapabilityAvailability.AuthenticatedOnly
            or CapabilityAvailability.Partial
            or CapabilityAvailability.Exclusive);
}
