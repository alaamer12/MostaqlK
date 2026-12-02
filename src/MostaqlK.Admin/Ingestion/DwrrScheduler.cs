namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Per-source deficit-weighted round robin over the hot, warm and cold lanes.
/// Discovery has a separate reserved bucket and therefore never enters this selector.
/// </summary>
public sealed class DwrrScheduler
{
    public const int LaneCount = 3;
    public const int DiscoveryLane = 1;
    public const int WarmLane = 2;
    public const int ColdLane = 3;

    private static readonly int[] DefaultQuanta = [6, 3, 2];
    private readonly int[] _quanta;
    private readonly int[] _deficit;
    private readonly object _gate = new();
    private int _cursor;
    private TimeSpan _rateLimitFreezeDuration;
    private DateTimeOffset _coldFrozenUntilUtc = DateTimeOffset.MinValue;

    public DwrrScheduler(
        IReadOnlyList<int>? quanta = null,
        TimeSpan? rateLimitFreezeDuration = null)
    {
        if (quanta is { Count: not LaneCount } || quanta?.Any(value => value <= 0) == true)
        {
            throw new ArgumentException("DWRR requires three positive lane quanta.", nameof(quanta));
        }

        _quanta = quanta?.ToArray() ?? DefaultQuanta.ToArray();
        _deficit = new int[LaneCount];
        _rateLimitFreezeDuration = rateLimitFreezeDuration ?? TimeSpan.FromMinutes(10);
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

    public int? SelectLane(IReadOnlySet<int> availableLanes, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            for (var attempt = 0; attempt < _quanta.Sum(); attempt++)
            {
                var index = _cursor;
                var lane = index + 1;

                if (lane == ColdLane && nowUtc < _coldFrozenUntilUtc)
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

    public void NoteLaneEmpty(int lane)
    {
        if (lane is < DiscoveryLane or > ColdLane)
        {
            return;
        }

        lock (_gate)
        {
            var index = lane - 1;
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
            var until = DateTimeOffset.UtcNow.Add(_rateLimitFreezeDuration);
            if (until > _coldFrozenUntilUtc)
            {
                _coldFrozenUntilUtc = until;
            }
        }
    }

    public bool IsColdFrozen(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return nowUtc < _coldFrozenUntilUtc;
        }
    }
}
