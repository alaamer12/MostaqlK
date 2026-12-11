using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Shorthands;

/// <summary>
/// Symmetric multiplicative jitter helper for polling and backoff intervals.
/// </summary>
public static class Jitter
{
    /// <summary>
    /// Applies symmetric random jitter in <c>[1 - jitterFraction, 1 + jitterFraction)</c>
    /// around <paramref name="baseValue"/>.
    /// </summary>
    public static FiniteDouble Apply(FiniteDouble baseValue, NonNegativeDouble jitterFraction, Random? rng = null)
    {
        Random generator = rng ?? Random.Shared;
        double result = baseValue.Value * (1.0 - jitterFraction.Value + (generator.NextDouble() * (2.0 * jitterFraction.Value)));
        return FiniteDouble.From(PlainDouble.From(result));
    }
}
