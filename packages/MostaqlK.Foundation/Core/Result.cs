using MostaqlK.Types.Primitives;

namespace MostaqlK.Core;

/// <summary>
/// Discriminated union representing either a successful value of type <typeparamref name="T"/>
/// or a <see cref="DomainError"/> describing why the operation failed.
/// </summary>
public readonly struct Result<T>
{
    public PlainBool IsOk { get; }
    public PlainBool IsError => !IsOk;

    private readonly T? _value;
    private readonly DomainError? _error;

    private Result(T value)
    {
        IsOk = PlainBool.True;
        _value = value;
        _error = null;
    }

    private Result(DomainError error)
    {
        IsOk = PlainBool.False;
        _value = default;
        _error = error;
    }

    public T Value => IsOk.Value
        ? _value!
        : throw new InvalidOperationException("Cannot access Value on an error Result.");

    public DomainError Error => !IsOk.Value
        ? _error!
        : throw new InvalidOperationException("Cannot access Error on an ok Result.");

    public static Result<T> Ok(T value) => new(value);

    public static Result<T> Err(DomainError error) => new(error);

    public TResult Match<TResult>(Func<T, TResult> onOk, Func<DomainError, TResult> onError) =>
        IsOk.Value ? onOk(_value!) : onError(_error!);

    public void Switch(Action<T> onOk, Action<DomainError> onError)
    {
        if (IsOk.Value)
        {
            onOk(_value!);
        }
        else
        {
            onError(_error!);
        }
    }
}
