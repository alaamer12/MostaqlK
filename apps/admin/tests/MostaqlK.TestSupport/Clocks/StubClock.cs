using Microsoft.Extensions.Time.Testing;
using MostaqlK.Types.Brands;

namespace MostaqlK.TestSupport.Clocks;

/// <summary>
/// Deterministic clock for tests — wraps the official
/// <c>Microsoft.Extensions.TimeProvider.Testing.FakeTimeProvider</c> and exposes
/// the <see cref="UtcTimestamp.Now(TimeProvider)"/>-compatible surface our
/// codebase already accepts. Use it anywhere a test needs pinned or advanced
/// time; never call <see cref="UtcTimestamp.Now()"/> parameterless in a
/// deterministic test.
/// </summary>
public sealed class StubClock
{
    private readonly FakeTimeProvider _inner;

    private StubClock(FakeTimeProvider inner) => _inner = inner;

    /// <summary>The underlying <see cref="TimeProvider"/> — pass to
    /// <c>UtcTimestamp.Now(provider)</c>, <c>UtcInstant.Now(provider)</c>, or any
    /// constructor parameter typed <see cref="TimeProvider"/>.</summary>
    public TimeProvider Provider => _inner;

    /// <summary>Current fake instant.</summary>
    public DateTimeOffset UtcNow => _inner.GetUtcNow();

    /// <summary>Clock pinned at <paramref name="instant"/> (default: 2026-01-01T00:00:00Z).</summary>
    public static StubClock Fixed(DateTimeOffset? instant = null)
    {
        var provider = new FakeTimeProvider(instant ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        return new StubClock(provider);
    }

    /// <summary>
    /// Clock frozen at the real current UTC instant — deterministic within a test run while
    /// staying aligned with wall-clock timestamps other components stamp themselves.
    /// </summary>
    public static StubClock Now() => new(new FakeTimeProvider(DateTimeOffset.UtcNow));

    /// <summary>Move the clock forward.</summary>
    public void Advance(TimeSpan delta) => _inner.Advance(delta);

    /// <summary>Re-pin the clock to an absolute instant.</summary>
    public void Set(DateTimeOffset instant) => _inner.SetUtcNow(instant);
}
