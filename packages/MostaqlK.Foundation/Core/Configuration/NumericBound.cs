using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// One layer's numeric interval for a setting: optional inclusive
/// <see cref="Min"/>/<see cref="Max"/> plus an optional catalog
/// <see cref="Default"/>. A bound with both ends present must satisfy
/// <c>Min &lt;= Max</c> — violation is a wiring defect and throws at
/// construction, never silently clamped.
/// </summary>
public sealed record NumericBound
{
    /// <summary>Creates a validated <see cref="NumericBound"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><c>Min &gt; Max</c>.</exception>
    public NumericBound(PlainInt? min, PlainInt? max, PlainInt? defaultValue = null)
    {
        if (min.HasValue && max.HasValue && min.Value.Value > max.Value.Value)
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "NumericBound Min must be <= Max.");
        }

        Min = min;
        Max = max;
        Default = defaultValue;
    }

    /// <summary>Inclusive lower bound, when the layer declares one.</summary>
    public PlainInt? Min { get; }

    /// <summary>Inclusive upper bound, when the layer declares one.</summary>
    public PlainInt? Max { get; }

    /// <summary>Catalog-declared default for the setting, when known.</summary>
    public PlainInt? Default { get; }

    /// <summary>Unbounded bound — imposes no constraint.</summary>
    public static NumericBound Unbounded { get; } = new(null, null);

    /// <summary>Fixed bound — clamps the effective value to exactly <paramref name="value"/>.</summary>
    public static NumericBound Fixed(PlainInt value) => new(value, value);
}
