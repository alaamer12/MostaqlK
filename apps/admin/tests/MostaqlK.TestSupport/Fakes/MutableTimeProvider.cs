using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// A <see cref="TimeProvider"/> whose clock tests can move. Starts pinned at
/// <paramref name="utcNow"/>; mutate via <see cref="UtcNow"/>, <see cref="Advance"/>, or
/// <see cref="SetUtcNow{T}"/>. Replaces the per-file <c>StubTimeProvider</c>/
/// <c>MutableTimeProvider</c>/<c>FixedTimeProvider</c> copies.
/// </summary>
public sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    /// <summary>Current fake instant (UTC).</summary>
    public UtcInstant UtcNow { get; set; } = UtcInstant.From(utcNow);

    /// <summary>Move the clock forward by <paramref name="amount"/>.</summary>
    public void Advance(TimeSpan amount) => UtcNow = UtcInstant.From(UtcNow.Value.Add(amount));

    /// <summary>Re-pin the clock to an absolute instant.</summary>
    public void SetUtcNow(UtcInstant instant) => UtcNow = instant;

    /// <summary>Re-pin the clock to an absolute instant.</summary>
    public void SetUtcNow(DateTimeOffset instant) => UtcNow = UtcInstant.From(instant);

    public override DateTimeOffset GetUtcNow() => UtcNow.Value; // boundary: TimeProvider.GetUtcNow BCL signature
}
