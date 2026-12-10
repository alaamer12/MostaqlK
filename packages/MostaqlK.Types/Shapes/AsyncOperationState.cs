using MostaqlK.Types.Brands;

namespace MostaqlK.Types.Shapes;

/// <summary>
/// Tier 3 closed tagged union modeling an asynchronous fetch/load lifecycle without overlapping
/// boolean flags (<c>isLoading</c> + <c>hasError</c> + <c>data</c> cannot coexist inconsistently).
/// Composes strictly from Tier 2 brands and Tier 3 shapes (zero Tier 1 primitives or raw types).
/// </summary>
/// <typeparam name="TData">Validated payload shape or brand carried only when <see cref="Ready"/>.</typeparam>
public abstract record AsyncOperationState<TData>
{
    private AsyncOperationState()
    {
    }

    /// <summary>Initial state before any load has started.</summary>
    public sealed record Idle : AsyncOperationState<TData>;

    /// <summary>Load or refresh is actively running.</summary>
    public sealed record Loading(UtcTimestamp StartedAtUtc) : AsyncOperationState<TData>;

    /// <summary>Load completed cleanly with typed payload <paramref name="Data"/>.</summary>
    public sealed record Ready(TData Data, UtcTimestamp LoadedAtUtc) : AsyncOperationState<TData>;

    /// <summary>Load failed with a canonical branded <paramref name="Code"/> and diagnostic message.</summary>
    public sealed record Failed(FailureCode Code, DiagnosticMessage Reason, UtcTimestamp FailedAtUtc)
        : AsyncOperationState<TData>;
}
