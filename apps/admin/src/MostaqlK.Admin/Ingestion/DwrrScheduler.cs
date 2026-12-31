using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Per-source deficit-weighted round robin over the hot, warm and cold lanes.
/// Discovery has a separate reserved bucket and therefore never enters this selector.
/// </summary>
public sealed class DwrrScheduler
{
    public const int LaneCount = 3;
    public const WorkLane DiscoveryLane = WorkLane.Discovery;
    public const WorkLane WarmLane = WorkLane.Warm;
    public const WorkLane ColdLane = WorkLane.Cold;

    private static readonly int[] DefaultQuanta = [6, 3, 2];
    private readonly int[] _quanta;
    private readonly int[] _deficit;
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private int _cursor;
    private TimeSpan _rateLimitFreezeDuration;
    private DateTimeOffset _coldFrozenUntilUtc = DateTimeOffset.MinValue;

    public DwrrScheduler(
        IReadOnlyList<PositiveInt>? quanta = null,
        TimeSpan? rateLimitFreezeDuration = null,
        TimeProvider? clock = null)
    {
        if (quanta is { Count: not LaneCount })
        {
            throw new ArgumentException("DWRR requires three positive lane quanta.", nameof(quanta));
        }

        _quanta = quanta?.Select(value => value.Value).ToArray() ?? DefaultQuanta.ToArray();
        _deficit = new int[LaneCount];
        _rateLimitFreezeDuration = rateLimitFreezeDuration ?? TimeSpan.FromMinutes(10);
        _clock = clock ?? TimeProvider.System;
    }

    public TimeSpan RateLimitFreezeDuration
    {
        get
        {
            lock (_gate)
            {
                return _rateLimitFreezeDuration;
            }
        }
    }

    public void ConfigureBackoff(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Backoff must be positive.");
        }

        lock (_gate)
        {
            _rateLimitFreezeDuration = duration;
        }
    }

    public WorkLane? SelectLane(IReadOnlySet<WorkLane> availableLanes, UtcTimestamp nowUtc)
    {
        lock (_gate)
        {
            var now = nowUtc.Primitive.Value;
            for (var attempt = 0; attempt < _quanta.Sum(); attempt++)
            {
                var index = _cursor;
                var lane = WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(index + 1)));

                if (lane == ColdLane && now < _coldFrozenUntilUtc)
                {
                    _deficit[index] = 0;
                    _cursor = (_cursor + 1) % LaneCount;
                    continue;
                }

                if (_deficit[index] <= 0)
                {
                    _deficit[index] = _quanta[index];
                }

                if (!availableLanes.Contains(lane))
                {
                    _deficit[index] = 0;
                    _cursor = (_cursor + 1) % LaneCount;
                    continue;
                }

                _deficit[index]--;
                if (_deficit[index] <= 0)
                {
                    _cursor = (_cursor + 1) % LaneCount;
                }

                return lane;
            }

            return null;
        }
    }

    public void NoteLaneEmpty(WorkLane lane)
    {
        if (!Enum.IsDefined(lane))
        {
            return;
        }

        lock (_gate)
        {
            var index = (int)lane - 1;
            _deficit[index] = 0;
            if (_cursor == index)
            {
                _cursor = (_cursor + 1) % LaneCount;
            }
        }
    }

    public void FreezeColdLane(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        lock (_gate)
        {
            var until = _clock.GetUtcNow().Add(duration);
            if (until > _coldFrozenUntilUtc)
            {
                _coldFrozenUntilUtc = until;
            }
        }
    }

    public PlainBool IsColdFrozen(UtcTimestamp nowUtc)
    {
        lock (_gate)
        {
            return PlainBool.From(nowUtc.Primitive.Value < _coldFrozenUntilUtc);
        }
    }
}
