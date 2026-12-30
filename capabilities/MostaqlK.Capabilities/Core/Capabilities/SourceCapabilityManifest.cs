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
    /// Resolves <paramref name="id"/> enforcing top-down ancestor ceilings: an
    /// <see cref="CapabilityAvailability.Unsupported"/> ancestor caps every descendant
    /// (children can never widen a blocked ancestor), and a
    /// <see cref="CapabilityAvailability.Partial"/> ancestor prevents descendants from
    /// promoting to <see cref="CapabilityAvailability.Public"/> or
    /// <see cref="CapabilityAvailability.Exclusive"/>. Undeclared everywhere resolves
    /// fail-closed to <see cref="CapabilityAvailability.Unsupported"/> (FC-001 baseline).
    /// </summary>
    public CapabilityResolution Resolve(CapabilityId id)
    {
        if (id == default)
        {
            throw new ArgumentException("CapabilityId must be initialized.", nameof(id));
        }

        // Collect declared ancestors from root down to immediate parent.
        var ancestorsTopDown = new List<(CapabilityId Id, CapabilityDeclaration Declaration)>();
        for (CapabilityId? ancestor = id.Parent; ancestor is { } node; ancestor = node.Parent)
        {
            if (_byId.TryGetValue(node, out CapabilityDeclaration? ancestorDecl))
            {
                ancestorsTopDown.Add((node, ancestorDecl));
            }
        }

        ancestorsTopDown.Reverse();

        if (_byId.TryGetValue(id, out CapabilityDeclaration? exact))
        {
            if (exact.Availability == CapabilityAvailability.Unsupported)
            {
                return new CapabilityResolution(
                    id,
                    CapabilityAvailability.Unsupported,
                    exact,
                    id,
                    IsExactMatch: PlainBool.True,
                    IsInherited: PlainBool.False);
            }

            // Enforce top-down ceiling from any stricter ancestor.
            foreach (var (ancestorId, ancestorDecl) in ancestorsTopDown)
            {
                if (ancestorDecl.Availability == CapabilityAvailability.Unsupported)
                {
                    return new CapabilityResolution(
                        id,
                        CapabilityAvailability.Unsupported,
                        ancestorDecl,
                        ancestorId,
                        IsExactMatch: PlainBool.False,
                        IsInherited: PlainBool.True);
                }

                if (ancestorDecl.Availability == CapabilityAvailability.Partial
                    && exact.Availability is CapabilityAvailability.Public or CapabilityAvailability.Exclusive)
                {
                    return new CapabilityResolution(
                        id,
                        CapabilityAvailability.Partial,
                        ancestorDecl,
                        ancestorId,
                        IsExactMatch: PlainBool.False,
                        IsInherited: PlainBool.True);
                }
            }

            return new CapabilityResolution(
                id,
                exact.Availability,
                exact,
                id,
                IsExactMatch: PlainBool.True,
                IsInherited: PlainBool.False);
        }

        if (ancestorsTopDown.Count > 0)
        {
            // Nearest declared ancestor provides the baseline identity, while any higher
            // stricter ancestor still applies its ceiling.
            var (nearestId, nearestDecl) = ancestorsTopDown[^1];
            foreach (var (ancestorId, ancestorDecl) in ancestorsTopDown)
            {
                if (ancestorDecl.Availability == CapabilityAvailability.Unsupported)
                {
                    return new CapabilityResolution(
                        id,
                        CapabilityAvailability.Unsupported,
                        nearestDecl.Availability == CapabilityAvailability.Unsupported ? nearestDecl : ancestorDecl,
                        nearestDecl.Availability == CapabilityAvailability.Unsupported ? nearestId : ancestorId,
                        IsExactMatch: PlainBool.False,
                        IsInherited: PlainBool.True);
                }

                if (ancestorDecl.Availability == CapabilityAvailability.Partial
                    && nearestDecl.Availability is CapabilityAvailability.Public or CapabilityAvailability.Exclusive)
                {
                    return new CapabilityResolution(
                        id,
                        CapabilityAvailability.Partial,
                        ancestorDecl,
                        ancestorId,
                        IsExactMatch: PlainBool.False,
                        IsInherited: PlainBool.True);
                }
            }

            return new CapabilityResolution(
                id,
                nearestDecl.Availability,
                nearestDecl,
                nearestId,
                IsExactMatch: PlainBool.False,
                IsInherited: PlainBool.True);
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
