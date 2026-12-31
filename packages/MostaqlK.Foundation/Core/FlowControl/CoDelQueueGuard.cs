using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// RFC 8289 CoDel sojourn-time guard protecting queue latency by shedding excess
/// <see cref="WorkLane.Cold"/> items only when sojourn stays above <c>target</c> (2s)
/// continuously for <c>interval</c> (10s). <see cref="WorkLane.Discovery"/> and <see cref="WorkLane.Warm"/>
/// items are constitutionally immune to shedding.
/// </summary>
public sealed class CoDelQueueGuard
{
    private readonly Lock _gate = new();
    private readonly TimeSpan _target;
    private readonly TimeSpan _interval;
    private UtcInstant? _firstAboveTargetUtc;

    /// <summary>Creates a new <see cref="CoDelQueueGuard"/> (defaults: target 2000ms, interval 10000ms).</summary>
    public CoDelQueueGuard(TimeSpan? target = null, TimeSpan? interval = null)
    {
        _target = target ?? TimeSpan.FromMilliseconds(2000);
        _interval = interval ?? TimeSpan.FromMilliseconds(10_000);
    }

    /// <summary>Returns true when the dequeued item should be shed to relieve queue bloat.</summary>
    public PlainBool ShouldShed(WorkLane lane, UtcInstant enqueuedAtUtc, UtcInstant nowUtc)
    {
        if (lane != WorkLane.Cold)
        {
            return PlainBool.False;
        }

        var sojourn = nowUtc.Value - enqueuedAtUtc.Value;
        lock (_gate)
        {
            if (sojourn <= _target)
            {
                _firstAboveTargetUtc = null;
                return PlainBool.False;
            }

            if (_firstAboveTargetUtc is null)
            {
                _firstAboveTargetUtc = nowUtc;
                return PlainBool.False;
            }

            return PlainBool.From((nowUtc.Value - _firstAboveTargetUtc.Value.Value) >= _interval);
        }
    }
}
