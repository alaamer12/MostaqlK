using MostaqlK.Core;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.FlowControl;

internal static class DelayWheelComparer
{
    internal static readonly IComparer<UtcInstant> Utc =
        Comparer<UtcInstant>.Create(static (left, right) => left.Value.UtcTicks.CompareTo(right.Value.UtcTicks));
}

/// <summary>
/// Non-blocking bounded min-heap delay wheel ordered by <see cref="UtcInstant"/>.
/// Eliminates holding worker slots or DB leases during retry backoff sleeps.
/// Overflow returns <c>FLW-008</c> (<see cref="FlowControlErrors.DelayWheelFull"/>) so callers
/// persist excess delayed items back to SQLite without unbounded heap growth.
/// </summary>
public sealed class DelayWheel<TWork>
{
    /// <summary>Default maximum number of delayed items retained in memory (ADR-0024 §2.2).</summary>
    public const int DefaultCapacity = 4096;

    private readonly Lock _gate = new();
    private readonly PriorityQueue<TWork, UtcInstant> _heap;
    private readonly PositiveInt _capacity;

    /// <summary>Creates a new <see cref="DelayWheel{TWork}"/> bounded to <paramref name="capacity"/> items.</summary>
    public DelayWheel(PositiveInt? capacity = null)
    {
        _capacity = capacity ?? PositiveInt.From(PlainInt.From(DefaultCapacity));
        _heap = new PriorityQueue<TWork, UtcInstant>(Math.Min(_capacity.Value, 64), DelayWheelComparer.Utc);
    }

    /// <summary>Maximum number of items held concurrently in memory.</summary>
    public PositiveInt Capacity => _capacity;

    /// <summary>Current number of queued delayed items.</summary>
    public NonNegativeInt Count
    {
        get
        {
            lock (_gate)
            {
                return NonNegativeInt.From(PlainInt.From(_heap.Count));
            }
        }
    }

    /// <summary>
    /// Enqueues <paramref name="item"/> to become ready at <paramref name="readyAtUtc"/>.
    /// Returns <see cref="FlowControlErrors.DelayWheelFull"/> (<c>FLW-008</c>) when at capacity.
    /// </summary>
    public Result<PlainBool> Schedule(TWork item, UtcInstant readyAtUtc)
    {
        lock (_gate)
        {
            if (_heap.Count >= _capacity.Value)
            {
                return Result<PlainBool>.Err(FlowControlErrors.DelayWheelFull(_capacity));
            }

            _heap.Enqueue(item, readyAtUtc);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
    }

    /// <summary>
    /// Pops and returns all items whose <c>readyAtUtc &lt;= nowUtc</c>, up to <paramref name="maxItems"/>,
    /// in ascending deadline order without blocking.
    /// </summary>
    public IReadOnlyList<TWork> DrainDue(UtcInstant nowUtc, PositiveInt? maxItems = null)
    {
        var limit = maxItems?.Value ?? int.MaxValue;
        List<TWork>? due = null;
        lock (_gate)
        {
            while (_heap.Count > 0
                && (due is null || due.Count < limit)
                && _heap.TryPeek(out _, out var readyAt)
                && readyAt.Value <= nowUtc.Value)
            {
                due ??= [];
                due.Add(_heap.Dequeue());
            }
        }

        return due ?? (IReadOnlyList<TWork>)[];
    }

    /// <summary>Peeks the earliest scheduled wakeup instant, or <see langword="null"/> when empty.</summary>
    public UtcInstant? PeekNextDueAtUtc()
    {
        lock (_gate)
        {
            return _heap.TryPeek(out _, out var readyAt) ? readyAt : null;
        }
    }

    /// <summary>Clears all queued entries (used during controlled shutdown/reset).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _heap.Clear();
        }
    }
}
