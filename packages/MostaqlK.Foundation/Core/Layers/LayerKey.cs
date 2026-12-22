using System.Collections.Immutable;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>One (axis, value) coordinate of a <see cref="LayerKey"/>.</summary>
public sealed record LayerCoordinate(LayerAxis Axis, NonEmptyString Value);

/// <summary>
/// The explicit coordinates a layer applies to. An empty key is the base layer; a one-pair key is
/// a single-axis layer; a multi-pair key is a tie-breaker that exists only where single-axis layers
/// collide. A layer matches a context when every coordinate equals the context's current value.
/// </summary>
public sealed class LayerKey : IEquatable<LayerKey>
{
    /// <summary>The base layer: applies to every context.</summary>
    public static readonly LayerKey Base = new();

    private readonly ImmutableArray<LayerCoordinate> _coordinates;

    public LayerKey(params LayerCoordinate[] coordinates)
    {
        _coordinates = coordinates
            .OrderBy(c => c.Axis)
            .ToImmutableArray();

        var duplicateAxis = _coordinates.GroupBy(c => c.Axis).FirstOrDefault(g => g.Count() > 1);
        if (duplicateAxis is not null)
        {
            throw new ArgumentException($"Layer key binds axis '{duplicateAxis.Key}' twice.");
        }
    }

    /// <summary>Number of coordinates — how specific this layer is. Base is 0.</summary>
    public NonNegativeInt Specificity => NonNegativeInt.From(PlainInt.From(_coordinates.Length));

    public IReadOnlyList<LayerCoordinate> Coordinates => _coordinates;

    /// <summary>True when every coordinate equals the context's value for that axis.</summary>
    public PlainBool Matches(IReadOnlyDictionary<LayerAxis, NonEmptyString> context)
    {
        foreach (var coordinate in _coordinates)
        {
            if (!context.TryGetValue(coordinate.Axis, out var current)
                || !string.Equals(current.Value, coordinate.Value.Value, StringComparison.Ordinal))
            {
                return PlainBool.False;
            }
        }

        return PlainBool.True;
    }

    /// <summary>Convenience: <c>LayerKey.For(LayerAxis.Source, ...)</c>.</summary>
    public static LayerKey For(LayerAxis axis, NonEmptyString value) => new(new LayerCoordinate(axis, value));

    /// <summary>
    /// Shorthand builder combining any subset of <paramref name="surface"/>,
    /// <paramref name="channel"/>, and <paramref name="source"/> into one <see cref="LayerKey"/>.
    /// </summary>
    public static LayerKey For(AppSurface? surface = null, LowercaseString? channel = null, SourceId? source = null)
    {
        var coordinates = new List<LayerCoordinate>(3);
        if (surface is { } s)
        {
            coordinates.Add(new LayerCoordinate(LayerAxis.Surface, NonEmptyString.From(s.ToWire())));
        }

        if (channel is { } c)
        {
            coordinates.Add(new LayerCoordinate(LayerAxis.Channel, NonEmptyString.From(c)));
        }

        if (source is { } src)
        {
            coordinates.Add(new LayerCoordinate(LayerAxis.Source, NonEmptyString.From(src.Primitive)));
        }

        return coordinates.Count == 0 ? Base : new LayerKey([.. coordinates]);
    }

    /// <summary>Shorthand for a single-surface layer key.</summary>
    public static LayerKey ForSurface(AppSurface surface) =>
        For(LayerAxis.Surface, NonEmptyString.From(surface.ToWire()));

    // boundary: IEquatable<LayerKey> interface-mandated signature.
    public bool Equals(LayerKey? other) =>
        other is not null && _coordinates.SequenceEqual(other._coordinates);

    // boundary: object override — mandated signature.
    public override bool Equals(object? obj) => Equals(obj as LayerKey);

    // boundary: object override — mandated signature.
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var coordinate in _coordinates)
        {
            hash.Add(coordinate);
        }

        return hash.ToHashCode();
    }

    public override string ToString() =>
        _coordinates.Length == 0 ? "{}" : "{" + string.Join(", ", _coordinates.Select(c => $"{c.Axis}={c.Value}")) + "}";
}
