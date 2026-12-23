namespace MostaqlK.Core.Primitives;

/// <summary>
/// Four-state patch value for partial-update (PATCH) semantics:
/// <see cref="State"/> is <see cref="PatchState.Unspecified"/> when the member was omitted,
/// <see cref="PatchState.Null"/> when it was explicitly JSON <c>null</c>, and
/// <see cref="PatchState.Value"/> when a real value was supplied. Collapses the classic
/// <c>null vs missing</c> ambiguity into one named type — never infer intent from
/// <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The patched member's value type.</typeparam>
public readonly record struct PatchValue<T>
{
    private readonly T? _value;

    private PatchValue(PatchState state, T? value)
    {
        State = state;
        _value = value;
    }

    /// <summary>Which of the three wire states this patch carries.</summary>
    public PatchState State { get; }

    /// <summary>Whether the member was omitted from the request.</summary>
    public bool IsUnspecified => State == PatchState.Unspecified;

    /// <summary>Whether the member was explicitly set to JSON <c>null</c>.</summary>
    public bool IsNull => State == PatchState.Null;

    /// <summary>Whether a concrete value was supplied.</summary>
    public bool HasValue => State == PatchState.Value;

    /// <summary>The supplied value; valid only when <see cref="HasValue"/> is <see langword="true"/>.</summary>
    public T? Value => HasValue ? _value : default;

    /// <summary>Member omitted — leave the stored value untouched.</summary>
    public static PatchValue<T> Unspecified { get; } = new(PatchState.Unspecified, default);

    /// <summary>Member explicitly set to <c>null</c> — clear the stored value.</summary>
    public static PatchValue<T> Null { get; } = new(PatchState.Null, default);

    /// <summary>Member carries a concrete value.</summary>
    public static PatchValue<T> From(T value) => new(PatchState.Value, value);

    /// <summary>Implicit conversion from a plain value to a <see cref="PatchState.Value"/> patch.</summary>
    public static implicit operator PatchValue<T>(T value) => From(value);
}

/// <summary>The three wire states a <see cref="PatchValue{T}"/> can carry.</summary>
public enum PatchState
{
    /// <summary>Member omitted from the request.</summary>
    Unspecified = 0,

    /// <summary>Member explicitly set to JSON <c>null</c>.</summary>
    Null = 1,

    /// <summary>Member carries a concrete value.</summary>
    Value = 2,
}
