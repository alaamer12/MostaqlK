using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Authority;

/// <summary>
/// Thread-safe, fault-isolated in-process implementation of <see cref="IAuthorityBus"/>. Assigns a
/// monotonic sequence number to every signal and isolates subscriber exceptions so one failing
/// enforcer never interrupts the writer or sibling subscribers.
/// </summary>
public sealed class InProcessAuthorityBus : IAuthorityBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
    private long _sequence;

    /// <inheritdoc />
    public void Publish<TSignal>(TSignal signal) where TSignal : IAuthoritySignal
    {
        ArgumentNullException.ThrowIfNull(signal);

        Delegate[] snapshot;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TSignal), out var list) || list.Count == 0)
            {
                return;
            }

            snapshot = [.. list];
        }

        long rawSequence = Interlocked.Increment(ref _sequence);
        var envelope = new AuthorityEnvelope<TSignal>(
            NonNegativeLong.From(PlainLong.From(rawSequence)),
            UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow)),
            signal);

        foreach (Delegate subscriber in snapshot)
        {
            try
            {
                ((Action<AuthorityEnvelope<TSignal>>)subscriber)(envelope);
            }
            catch (Exception ex)
            {
                InteractionLogger.Failure(PlainString.From($"{nameof(InProcessAuthorityBus)}.{typeof(TSignal).Name}"), new DomainError(
                        Code: NonEmptyString.From(PlainString.From("AUTH-BUS-001")),
                        InternalMessage: NonEmptyString.From(PlainString.From($"Authority subscriber failed for '{typeof(TSignal).Name}': {ex.Message}")),
                        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر تنفيذ تحديث داخلي في إحدى وحدات التشغيل.")),
                        Cause: ex));
            }
        }
    }

    /// <inheritdoc />
    public IDisposable Subscribe<TSignal>(Action<AuthorityEnvelope<TSignal>> handler) where TSignal : IAuthoritySignal
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TSignal), out var list))
            {
                list = [];
                _handlers[typeof(TSignal)] = list;
            }

            list.Add(handler);
        }

        return new Subscription(() => Remove<TSignal>(handler));
    }

    private void Remove<TSignal>(Action<AuthorityEnvelope<TSignal>> handler) where TSignal : IAuthoritySignal
    {
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TSignal), out var list))
            {
                return;
            }

            list.Remove(handler);
            if (list.Count == 0)
            {
                _handlers.Remove(typeof(TSignal));
            }
        }
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}
