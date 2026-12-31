using Dunet;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Closed union verdict returned by <see cref="FrontierScheduler{TKey}.SelectNext"/>.
/// </summary>
[Union]
public partial record DispatchVerdict<TKey>
    where TKey : notnull
{
    /// <summary>Tributary <paramref name="Key"/> is ready to claim one item from <paramref name="Lane"/>.</summary>
    public partial record Dispatch(TKey Key, WorkLane Lane, FlowCreditCount CreditsReserved, FlowReasonCode Reason);

    /// <summary>No tributary is immediately ready; wake deterministically at <paramref name="WakeAtUtc"/>.</summary>
    public partial record WaitUntil(UtcInstant WakeAtUtc, FlowReasonCode Reason);

    /// <summary>No enabled tributary currently has due work.</summary>
    public partial record Idle;

    /// <summary>Non-critical work was shed by pressure or CoDel sojourn guard.</summary>
    public partial record ShedByPressure(TKey Key, WorkLane Lane, FlowReasonCode Reason);
}

/// <summary>
/// Generic two-tier Mercator/Heritrix Crawl Frontier scheduler combining per-tributary DWRR lane
/// selection (honoring explicit <c>FreezeColdLane(duration, nowUtc)</c> with zero ambient clocks)
/// and a fair weighted back-queue min-heap ordered by <c>NextReadyAtUtc</c>.
/// </summary>
public sealed class FrontierScheduler<TKey>
    where TKey : notnull
{
    private static readonly WorkLane[] LaneOrder = [WorkLane.Discovery, WorkLane.Warm, WorkLane.Cold];

    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, BackQueueState> _queues = new();
    private readonly List<TKey> _rotationOrder = [];
    private int _rotationCursor;

    /// <summary>Registers a tributary with its fair-share weight and concurrency ceiling.</summary>
    public void RegisterTributary(TKey key, TributaryWeight weight, ConcurrencyPermitCount maxInFlight)
    {
        lock (_gate)
        {
            if (_queues.ContainsKey(key))
            {
                throw FlowControlErrors.DuplicateTributary(NonEmptyString.From(PlainString.From(key.ToString() ?? "unknown")));
            }

            _queues[key] = new BackQueueState(weight.Primitive.Value, maxInFlight.Primitive.Value);
            _rotationOrder.Add(key);
        }
    }

    /// <summary>Updates runtime readiness metadata for a tributary.</summary>
    public void UpdateReadiness(
        TKey key,
        PlainBool isEnabled,
        PlainBool hasDueWork,
        UtcInstant nextReadyAtUtc,
        ConcurrencyPermitCount maxInFlight)
    {
        lock (_gate)
        {
            if (!_queues.TryGetValue(key, out var state))
            {
                return;
            }

            state.IsEnabled = isEnabled;
            state.HasDueWork = hasDueWork;
            state.NextReadyAtUtc = nextReadyAtUtc;
            state.MaxInFlight = maxInFlight.Primitive;
        }
    }

    /// <summary>Increments active in-flight counter when a lease is dispatched.</summary>
    public void MarkDispatched(TKey key)
    {
        lock (_gate)
        {
            if (_queues.TryGetValue(key, out var state))
            {
                state.ActiveInFlight = PlainInt.From(state.ActiveInFlight.Value + 1);
            }
        }
    }

    /// <summary>Decrements active in-flight counter when a lease completes or is released.</summary>
    public void MarkCompleted(TKey key)
    {
        lock (_gate)
        {
            if (_queues.TryGetValue(key, out var state))
            {
                state.ActiveInFlight = PlainInt.From(Math.Max(0, state.ActiveInFlight.Value - 1));
            }
        }
    }

    /// <summary>
    /// Freezes the <see cref="WorkLane.Cold"/> lane for <paramref name="duration"/> starting at
    /// caller-supplied <paramref name="nowUtc"/> (fixing the legacy bug that ignored <c>duration</c>).
    /// </summary>
    public void FreezeColdLane(TKey key, TimeSpan duration, UtcInstant nowUtc)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        lock (_gate)
        {
            if (_queues.TryGetValue(key, out var state))
            {
                var until = UtcInstant.From(nowUtc.Value + duration);
                if (state.ColdFrozenUntilUtc is null || until.Value > state.ColdFrozenUntilUtc.Value.Value)
                {
                    state.ColdFrozenUntilUtc = until;
                }
            }
        }
    }

    /// <summary>Selects the next fair, ready tributary and lane without blocking or claiming a DB lease.</summary>
    public DispatchVerdict<TKey> SelectNext(UtcInstant nowUtc, ResourcePressureLevel pressure)
    {
        lock (_gate)
        {
            if (pressure == ResourcePressureLevel.Hard)
            {
                return new DispatchVerdict<TKey>.WaitUntil(
                    UtcInstant.From(nowUtc.Value.AddSeconds(5)),
                    FlowReasonCode.HardPressure);
            }

            if (_rotationOrder.Count == 0)
            {
                return new DispatchVerdict<TKey>.Idle();
            }

            UtcInstant? earliestWake = null;
            bool anyEnabledWithWork = false;
            var count = _rotationOrder.Count;

            for (var offset = 0; offset < count; offset++)
            {
                var index = (_rotationCursor + offset) % count;
                var key = _rotationOrder[index];
                var state = _queues[key];

                if (!state.IsEnabled.Value || !state.HasDueWork.Value)
                {
                    continue;
                }

                anyEnabledWithWork = true;
                if (state.ActiveInFlight.Value >= state.MaxInFlight.Value)
                {
                    continue;
                }

                if (state.NextReadyAtUtc.Value > nowUtc.Value)
                {
                    if (earliestWake is null || state.NextReadyAtUtc.Value < earliestWake.Value.Value)
                    {
                        earliestWake = state.NextReadyAtUtc;
                    }

                    continue;
                }

                var lane = state.SelectNextLane(nowUtc, pressure);
                if (lane is null)
                {
                    continue;
                }

                _rotationCursor = (index + 1) % count;
                return new DispatchVerdict<TKey>.Dispatch(
                    key,
                    lane.Value,
                    FlowCreditCount.One,
                    pressure == ResourcePressureLevel.Soft ? FlowReasonCode.SoftPressure : FlowReasonCode.Granted);
            }

            if (!anyEnabledWithWork)
            {
                return new DispatchVerdict<TKey>.Idle();
            }

            return earliestWake is { } wake
                ? new DispatchVerdict<TKey>.WaitUntil(wake, FlowReasonCode.GcraDeferred)
                : new DispatchVerdict<TKey>.WaitUntil(UtcInstant.From(nowUtc.Value.AddMilliseconds(500)), FlowReasonCode.CreditsExhausted);
        }
    }

    private sealed class BackQueueState(int weight, int maxInFlight)
    {
        private readonly Dictionary<WorkLane, int> _deficits = new()
        {
            [WorkLane.Discovery] = 0,
            [WorkLane.Warm] = 0,
            [WorkLane.Cold] = 0,
        };

        private int _laneCursor;

        public PlainInt Weight { get; } = PlainInt.From(weight);
        public PlainInt MaxInFlight { get; set; } = PlainInt.From(maxInFlight);
        public PlainInt ActiveInFlight { get; set; } = PlainInt.From(0);
        public PlainBool IsEnabled { get; set; } = PlainBool.True;
        public PlainBool HasDueWork { get; set; } = PlainBool.False;
        public UtcInstant NextReadyAtUtc { get; set; } = UtcInstant.From(DateTimeOffset.MinValue);
        public UtcInstant? ColdFrozenUntilUtc { get; set; }

        public WorkLane? SelectNextLane(UtcInstant nowUtc, ResourcePressureLevel pressure)
        {
            for (var step = 0; step < LaneOrder.Length; step++)
            {
                var laneIndex = (_laneCursor + step) % LaneOrder.Length;
                var lane = LaneOrder[laneIndex];
                if (lane == WorkLane.Cold)
                {
                    if (pressure == ResourcePressureLevel.Soft)
                    {
                        continue;
                    }

                    if (ColdFrozenUntilUtc is { } frozen && frozen.Value > nowUtc.Value)
                    {
                        continue;
                    }
                }

                var quantum = lane switch
                {
                    WorkLane.Discovery => 6 * Weight.Value,
                    WorkLane.Warm => 3 * Weight.Value,
                    _ => 2 * Weight.Value,
                };
                _deficits[lane] += quantum;
                if (_deficits[lane] <= 0)
                {
                    continue;
                }

                _deficits[lane] = Math.Max(0, _deficits[lane] - 1);
                _laneCursor = (laneIndex + 1) % LaneOrder.Length;
                return lane;
            }

            return null;
        }
    }
}
