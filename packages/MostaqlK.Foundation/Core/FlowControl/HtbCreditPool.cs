using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Lease token returned by <see cref="HtbCreditPool{TKey}"/> and released strictly after durable commit.
/// </summary>
public readonly record struct CreditToken(
    PlainLong SequenceId,
    PlainInt ExclusiveConsumed,
    PlainInt FloatingConsumed);

/// <summary>
/// Linux TC HTB + Apache Flink credit-based buffer pool generic over <typeparamref name="TKey"/>.
/// Reserves exclusive starvation-proof credits (<c>minShare</c>) per active tributary and divides
/// shared floating credits up to each tributary's ceiling under Loop B pressure scaling
/// (<c>Normal = 100%</c>, <c>Soft = 50%</c>, <c>Hard = 0%</c>).
/// </summary>
public sealed class HtbCreditPool<TKey>
    where TKey : notnull
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, TributaryCredits> _tributaries = new();
    private int _floatingCapacity;
    private int _floatingInUse;
    private long _nextSequence;

    /// <summary>Creates a new <see cref="HtbCreditPool{TKey}"/> with the specified shared floating credit capacity.</summary>
    public HtbCreditPool(FlowCreditCount floatingCapacity)
    {
        _floatingCapacity = floatingCapacity.Primitive.Value;
    }

    /// <summary>Registers a tributary with its exclusive guaranteed credits and maximum allowed ceiling.</summary>
    public void RegisterTributary(TKey key, FlowCreditCount exclusiveGuaranteed, FlowCreditCount ceiling)
    {
        lock (_gate)
        {
            if (_tributaries.ContainsKey(key))
            {
                throw FlowControlErrors.DuplicateTributary(NonEmptyString.From(PlainString.From(key.ToString() ?? "unknown")));
            }

            _tributaries[key] = new TributaryCredits(exclusiveGuaranteed.Primitive.Value, Math.Max(exclusiveGuaranteed.Primitive.Value, ceiling.Primitive.Value));
        }
    }

    /// <summary>Updates the shared floating pool capacity dynamically.</summary>
    public void SetFloatingCapacity(FlowCreditCount floatingCapacity)
    {
        lock (_gate)
        {
            _floatingCapacity = floatingCapacity.Primitive.Value;
        }
    }

    /// <summary>Total floating credits currently held across active operations.</summary>
    public PlainInt FloatingInUse
    {
        get
        {
            lock (_gate)
            {
                return PlainInt.From(_floatingInUse);
            }
        }
    }

    /// <summary>Attempts to acquire <paramref name="cost"/> credits for <paramref name="key"/> without blocking.</summary>
    public bool TryAcquire(TKey key, FlowCreditCount cost, ResourcePressureLevel pressure, out CreditToken token)
    {
        var required = Math.Max(1, cost.Primitive.Value);
        lock (_gate)
        {
            if (pressure == ResourcePressureLevel.Hard || !_tributaries.TryGetValue(key, out var state))
            {
                token = default;
                return false;
            }

            var active = state.ExclusiveInUse.Value + state.FloatingInUse.Value;
            if (active + required > state.Ceiling.Value)
            {
                token = default;
                return false;
            }

            var availableExclusive = Math.Max(0, state.ExclusiveGuaranteed.Value - state.ExclusiveInUse.Value);
            var takeExclusive = Math.Min(availableExclusive, required);
            var remaining = required - takeExclusive;

            var effectiveFloatingCap = pressure == ResourcePressureLevel.Soft
                ? _floatingCapacity / 2
                : _floatingCapacity;
            var availableFloating = Math.Max(0, effectiveFloatingCap - _floatingInUse);
            if (remaining > availableFloating)
            {
                token = default;
                return false;
            }

            state.ExclusiveInUse = PlainInt.From(state.ExclusiveInUse.Value + takeExclusive);
            state.FloatingInUse = PlainInt.From(state.FloatingInUse.Value + remaining);
            _floatingInUse += remaining;
            token = new CreditToken(PlainLong.From(++_nextSequence), PlainInt.From(takeExclusive), PlainInt.From(remaining));
            return true;
        }
    }

    /// <summary>Releases previously reserved credits strictly after durable commit completion.</summary>
    public void Release(TKey key, CreditToken token)
    {
        lock (_gate)
        {
            if (_tributaries.TryGetValue(key, out var state))
            {
                state.ExclusiveInUse = PlainInt.From(Math.Max(0, state.ExclusiveInUse.Value - token.ExclusiveConsumed.Value));
                state.FloatingInUse = PlainInt.From(Math.Max(0, state.FloatingInUse.Value - token.FloatingConsumed.Value));
            }

            _floatingInUse = Math.Max(0, _floatingInUse - token.FloatingConsumed.Value);
        }
    }

    private sealed class TributaryCredits(int exclusiveGuaranteed, int ceiling)
    {
        public PlainInt ExclusiveGuaranteed { get; } = PlainInt.From(exclusiveGuaranteed);
        public PlainInt Ceiling { get; } = PlainInt.From(ceiling);
        public PlainInt ExclusiveInUse { get; set; } = PlainInt.From(0);
        public PlainInt FloatingInUse { get; set; } = PlainInt.From(0);
    }
}
