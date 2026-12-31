using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Services.FlowControl;

/// <summary>
/// Single unified <see cref="ISourceRequestGate"/> replacing legacy double-gating (<c>FLW-W02</c>).
/// Uses an <see cref="AsyncLocal{T}"/> reserved permit scope so a pre-admitted hop-0 request
/// consumes its existing permit without double-charging <see cref="FlowCoordinator"/>, while any
/// redirect hop (1..3) acquires a fresh permit automatically.
/// </summary>
public sealed class FlowRequestGate : ISourceRequestGate
{
    private readonly FlowCoordinator _coordinator;
    private readonly SourceId _source;
    private readonly AsyncLocal<ReservedFlowPermit?> _reserved = new();

    /// <summary>Creates a request gate bound to <paramref name="source"/> on <paramref name="coordinator"/>.</summary>
    public FlowRequestGate(FlowCoordinator coordinator, SourceId source)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _source = source;
    }

    /// <summary>
    /// Attaches a pre-admitted hop-0 permit to the current async execution flow.
    /// Disposed automatically when the logical request finishes.
    /// </summary>
    public IDisposable BeginReservedPermitScope(SourceRequestKind kind, FlowPermitLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);

        var previous = _reserved.Value;
        var current = new ReservedFlowPermit(_source, kind, lease);
        _reserved.Value = current;
        return new PermitScope(() => _reserved.Value = previous);
    }

    /// <inheritdoc />
    public async Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default)
    {
        var reserved = _reserved.Value;
        if (reserved is not null && reserved.TryConsume(_source, kind).Value)
        {
            return;
        }

        _ = await _coordinator.AcquireAsync(_source, kind, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private sealed class ReservedFlowPermit(SourceId source, SourceRequestKind kind, FlowPermitLease lease)
    {
        private int _consumed;

        public SourceId Source { get; } = source;
        public SourceRequestKind Kind { get; } = kind;
        public FlowPermitLease Lease { get; } = lease;

        public PlainBool TryConsume(SourceId targetSource, SourceRequestKind targetKind)
        {
            if (Source != targetSource || Kind != targetKind)
            {
                return PlainBool.False;
            }

            return PlainBool.From(Interlocked.Exchange(ref _consumed, 1) == 0);
        }
    }

    private sealed class PermitScope(Action onDispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                onDispose();
            }
        }
    }
}
