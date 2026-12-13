using System.Globalization;
using System.Text.Json.Serialization;

namespace MostaqlK.Types.Primitives;

/// <summary>Tier 1 plain wrapper around a 32-bit signed integer.</summary>
[JsonConverter(typeof(PlainIntJsonConverter))]
public readonly record struct PlainInt(int Value)
{
    /// <summary>Wraps a raw integer at a system boundary.</summary>
    public static PlainInt From(int value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 integer refinement guaranteeing <c>Value &gt;= 0</c>.</summary>
[JsonConverter(typeof(NonNegativeIntJsonConverter))]
public readonly record struct NonNegativeInt : IComparable<NonNegativeInt>, IComparable
{
    /// <summary>Validated non-negative integer value.</summary>
    public int Value { get; }

    private NonNegativeInt(int value) => Value = value;

    /// <summary>Zero instance.</summary>
    public static NonNegativeInt Zero { get; } = new(0);

    /// <summary>Refines <paramref name="input"/> to <see cref="NonNegativeInt"/> or throws.</summary>
    public static NonNegativeInt From(PlainInt input) =>
        TryFrom(input, out NonNegativeInt parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected integer >= 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="NonNegativeInt"/>.</summary>
    public static bool TryFrom(PlainInt input, out NonNegativeInt result)
    {
        if (input.Value < 0)
        {
            result = default;
            return false;
        }

        result = new NonNegativeInt(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="PlainInt"/>.</summary>
    public static implicit operator PlainInt(NonNegativeInt value) => new(value.Value);

    /// <inheritdoc />
    public int CompareTo(NonNegativeInt other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public int CompareTo(object? obj) =>
        obj is NonNegativeInt other
            ? CompareTo(other)
            : throw new ArgumentException($"Object must be of type {nameof(NonNegativeInt)}.", nameof(obj));

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool operator <(NonNegativeInt left, NonNegativeInt right) => Comparer<NonNegativeInt>.Default.Compare(left, right) < 0;
    public static bool operator <=(NonNegativeInt left, NonNegativeInt right) => Comparer<NonNegativeInt>.Default.Compare(left, right) <= 0;
    public static bool operator >(NonNegativeInt left, NonNegativeInt right) => Comparer<NonNegativeInt>.Default.Compare(left, right) > 0;
    public static bool operator >=(NonNegativeInt left, NonNegativeInt right) => Comparer<NonNegativeInt>.Default.Compare(left, right) >= 0;
}

/// <summary>Tier 1 integer refinement guaranteeing <c>Value &gt; 0</c>.</summary>
[JsonConverter(typeof(PositiveIntJsonConverter))]
public readonly record struct PositiveInt : IComparable<PositiveInt>, IComparable
{
    /// <summary>Validated strictly positive integer value.</summary>
    public int Value { get; }

    private PositiveInt(int value) => Value = value;

    /// <summary>Refines <paramref name="input"/> to <see cref="PositiveInt"/> or throws.</summary>
    public static PositiveInt From(PlainInt input) =>
        TryFrom(input, out PositiveInt parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected integer > 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="PositiveInt"/>.</summary>
    public static bool TryFrom(PlainInt input, out PositiveInt result)
    {
        if (input.Value <= 0)
        {
            result = default;
            return false;
        }

        result = new PositiveInt(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="NonNegativeInt"/>.</summary>
    public static implicit operator NonNegativeInt(PositiveInt value) =>
        NonNegativeInt.From(new PlainInt(value.Value));

    /// <summary>Implicit upward widening to <see cref="PlainInt"/>.</summary>
    public static implicit operator PlainInt(PositiveInt value) => new(value.Value);

    /// <inheritdoc />
    public int CompareTo(PositiveInt other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public int CompareTo(object? obj) =>
        obj is PositiveInt other
            ? CompareTo(other)
            : throw new ArgumentException($"Object must be of type {nameof(PositiveInt)}.", nameof(obj));

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool operator <(PositiveInt left, PositiveInt right) => Comparer<PositiveInt>.Default.Compare(left, right) < 0;
    public static bool operator <=(PositiveInt left, PositiveInt right) => Comparer<PositiveInt>.Default.Compare(left, right) <= 0;
    public static bool operator >(PositiveInt left, PositiveInt right) => Comparer<PositiveInt>.Default.Compare(left, right) > 0;
    public static bool operator >=(PositiveInt left, PositiveInt right) => Comparer<PositiveInt>.Default.Compare(left, right) >= 0;
}

/// <summary>Tier 1 plain wrapper around a 64-bit signed integer.</summary>
[JsonConverter(typeof(PlainLongJsonConverter))]
public readonly record struct PlainLong(long Value)
{
    /// <summary>Wraps a raw 64-bit integer at a system boundary.</summary>
    public static PlainLong From(long value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 64-bit integer refinement guaranteeing <c>Value &gt;= 0</c>.</summary>
[JsonConverter(typeof(NonNegativeLongJsonConverter))]
public readonly record struct NonNegativeLong
{
    /// <summary>Validated non-negative 64-bit integer value.</summary>
    public long Value { get; }

    private NonNegativeLong(long value) => Value = value;

    /// <summary>Zero instance.</summary>
    public static NonNegativeLong Zero { get; } = new(0L);

    /// <summary>Refines <paramref name="input"/> to <see cref="NonNegativeLong"/> or throws.</summary>
    public static NonNegativeLong From(PlainLong input) =>
        TryFrom(input, out NonNegativeLong parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected 64-bit integer >= 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="NonNegativeLong"/>.</summary>
    public static bool TryFrom(PlainLong input, out NonNegativeLong result)
    {
        if (input.Value < 0L)
        {
            result = default;
            return false;
        }

        result = new NonNegativeLong(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="PlainLong"/>.</summary>
    public static implicit operator PlainLong(NonNegativeLong value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 64-bit integer refinement guaranteeing <c>Value &gt; 0</c>.</summary>
[JsonConverter(typeof(PositiveLongJsonConverter))]
public readonly record struct PositiveLong
{
    /// <summary>Validated strictly positive 64-bit integer value.</summary>
    public long Value { get; }

    private PositiveLong(long value) => Value = value;

    /// <summary>Refines <paramref name="input"/> to <see cref="PositiveLong"/> or throws.</summary>
    public static PositiveLong From(PlainLong input) =>
        TryFrom(input, out PositiveLong parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected 64-bit integer > 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="PositiveLong"/>.</summary>
    public static bool TryFrom(PlainLong input, out PositiveLong result)
    {
        if (input.Value <= 0L)
        {
            result = default;
            return false;
        }

        result = new PositiveLong(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="NonNegativeLong"/>.</summary>
    public static implicit operator NonNegativeLong(PositiveLong value) =>
        NonNegativeLong.From(new PlainLong(value.Value));

    /// <summary>Implicit upward widening to <see cref="PlainLong"/>.</summary>
    public static implicit operator PlainLong(PositiveLong value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 plain wrapper around a CLR <see langword="decimal"/>.</summary>
[JsonConverter(typeof(PlainDecimalJsonConverter))]
public readonly record struct PlainDecimal(decimal Value)
{
    /// <summary>Wraps a raw decimal at a system boundary.</summary>
    public static PlainDecimal From(decimal value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 decimal refinement guaranteeing <c>Value &gt;= 0m</c>.</summary>
[JsonConverter(typeof(NonNegativeDecimalJsonConverter))]
public readonly record struct NonNegativeDecimal
{
    /// <summary>Validated non-negative decimal value.</summary>
    public decimal Value { get; }

    private NonNegativeDecimal(decimal value) => Value = value;

    /// <summary>Zero decimal instance.</summary>
    public static NonNegativeDecimal Zero { get; } = new(0m);

    /// <summary>Refines <paramref name="input"/> to <see cref="NonNegativeDecimal"/> or throws.</summary>
    public static NonNegativeDecimal From(PlainDecimal input) =>
        TryFrom(input, out NonNegativeDecimal parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected decimal >= 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="NonNegativeDecimal"/>.</summary>
    public static bool TryFrom(PlainDecimal input, out NonNegativeDecimal result)
    {
        if (input.Value < 0m)
        {
            result = default;
            return false;
        }

        result = new NonNegativeDecimal(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="PlainDecimal"/>.</summary>
    public static implicit operator PlainDecimal(NonNegativeDecimal value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 decimal refinement guaranteeing <c>Value &gt; 0m</c>.</summary>
[JsonConverter(typeof(PositiveDecimalJsonConverter))]
public readonly record struct PositiveDecimal
{
    /// <summary>Validated strictly positive decimal value.</summary>
    public decimal Value { get; }

    private PositiveDecimal(decimal value) => Value = value;

    /// <summary>Refines <paramref name="input"/> to <see cref="PositiveDecimal"/> or throws.</summary>
    public static PositiveDecimal From(PlainDecimal input) =>
        TryFrom(input, out PositiveDecimal parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected decimal > 0.");

    /// <summary>Attempts to refine <paramref name="input"/> to <see cref="PositiveDecimal"/>.</summary>
    public static bool TryFrom(PlainDecimal input, out PositiveDecimal result)
    {
        if (input.Value <= 0m)
        {
            result = default;
            return false;
        }

        result = new PositiveDecimal(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="NonNegativeDecimal"/>.</summary>
    public static implicit operator NonNegativeDecimal(PositiveDecimal value) =>
        NonNegativeDecimal.From(new PlainDecimal(value.Value));

    /// <summary>Implicit upward widening to <see cref="PlainDecimal"/>.</summary>
    public static implicit operator PlainDecimal(PositiveDecimal value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 decimal refinement guaranteeing inclusive percentage bounds <c>[0m, 100m]</c>.</summary>
[JsonConverter(typeof(PercentageDecimalJsonConverter))]
public readonly record struct PercentageDecimal
{
    /// <summary>Validated percentage in <c>[0m, 100m]</c>.</summary>
    public decimal Value { get; }

    private PercentageDecimal(decimal value) => Value = value;

    /// <summary>Refines <paramref name="input"/> into a <see cref="PercentageDecimal"/> or throws.</summary>
    public static PercentageDecimal From(PlainDecimal input) =>
        TryFrom(input, out PercentageDecimal parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected percentage between 0 and 100.");

    /// <summary>Attempts to refine <paramref name="input"/> into <see cref="PercentageDecimal"/>.</summary>
    public static bool TryFrom(PlainDecimal input, out PercentageDecimal result)
    {
        if (input.Value < 0m || input.Value > 100m)
        {
            result = default;
            return false;
        }

        result = new PercentageDecimal(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="NonNegativeDecimal"/>.</summary>
    public static implicit operator NonNegativeDecimal(PercentageDecimal value) =>
        NonNegativeDecimal.From(new PlainDecimal(value.Value));

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tier 1 plain wrapper around a 64-bit IEEE floating-point number.</summary>
[JsonConverter(typeof(PlainDoubleJsonConverter))]
public readonly record struct PlainDouble(double Value)
{
    /// <summary>Wraps a raw double at a system boundary.</summary>
    public static PlainDouble From(double value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// Tier 1 floating-point refinement rejecting <see cref="double.NaN"/> and <c>±Infinity</c>
/// and canonicalizing negative zero (<c>-0.0</c>) to <c>+0.0</c>.
/// </summary>
[JsonConverter(typeof(FiniteDoubleJsonConverter))]
public readonly record struct FiniteDouble
{
    /// <summary>Validated finite double value with <c>-0.0</c> normalized to <c>0.0</c>.</summary>
    public double Value { get; }

    private FiniteDouble(double value) => Value = value == 0.0d ? 0.0d : value;

    /// <summary>Refines <paramref name="input"/> into a <see cref="FiniteDouble"/> or throws.</summary>
    public static FiniteDouble From(PlainDouble input) =>
        TryFrom(input, out FiniteDouble parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected finite double.");

    /// <summary>Attempts to refine <paramref name="input"/> into a <see cref="FiniteDouble"/>.</summary>
    public static bool TryFrom(PlainDouble input, out FiniteDouble result)
    {
        if (!double.IsFinite(input.Value))
        {
            result = default;
            return false;
        }

        result = new FiniteDouble(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="PlainDouble"/>.</summary>
    public static implicit operator PlainDouble(FiniteDouble value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// Tier 1 floating-point refinement guaranteeing a finite, non-negative value (<c>&gt;= 0.0</c>,
/// with <c>-0.0</c> normalized to <c>+0.0</c>).
/// </summary>
[JsonConverter(typeof(NonNegativeDoubleJsonConverter))]
public readonly record struct NonNegativeDouble
{
    /// <summary>Zero non-negative double.</summary>
    public static NonNegativeDouble Zero { get; } = new(0.0d);

    /// <summary>Validated finite non-negative double value.</summary>
    public double Value { get; }

    private NonNegativeDouble(double value) => Value = value == 0.0d ? 0.0d : value;

    /// <summary>Refines <paramref name="input"/> into a <see cref="NonNegativeDouble"/> or throws.</summary>
    public static NonNegativeDouble From(PlainDouble input) =>
        TryFrom(input, out NonNegativeDouble parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected finite non-negative double.");

    /// <summary>Attempts to refine <paramref name="input"/> into a <see cref="NonNegativeDouble"/>.</summary>
    public static bool TryFrom(PlainDouble input, out NonNegativeDouble result)
    {
        if (!double.IsFinite(input.Value) || input.Value < 0.0d)
        {
            result = default;
            return false;
        }

        result = new NonNegativeDouble(input.Value);
        return true;
    }

    /// <summary>Upward total conversion to <see cref="FiniteDouble"/>.</summary>
    public FiniteDouble AsFinite() => FiniteDouble.From(new PlainDouble(Value));

    /// <summary>Implicit upward widening to <see cref="FiniteDouble"/>.</summary>
    public static implicit operator FiniteDouble(NonNegativeDouble value) => value.AsFinite();

    /// <summary>Implicit upward widening to <see cref="PlainDouble"/>.</summary>
    public static implicit operator PlainDouble(NonNegativeDouble value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// Tier 1 floating-point refinement guaranteeing a strictly positive finite value (<c>&gt; 0.0</c>).
/// </summary>
[JsonConverter(typeof(PositiveDoubleJsonConverter))]
public readonly record struct PositiveDouble
{
    /// <summary>Validated finite strictly positive double value.</summary>
    public double Value { get; }

    private PositiveDouble(double value) => Value = value;

    /// <summary>Refines <paramref name="input"/> into a <see cref="PositiveDouble"/> or throws.</summary>
    public static PositiveDouble From(PlainDouble input) =>
        TryFrom(input, out PositiveDouble parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected finite strictly positive double.");

    /// <summary>Attempts to refine <paramref name="input"/> into a <see cref="PositiveDouble"/>.</summary>
    public static bool TryFrom(PlainDouble input, out PositiveDouble result)
    {
        if (!double.IsFinite(input.Value) || input.Value <= 0.0d)
        {
            result = default;
            return false;
        }

        result = new PositiveDouble(input.Value);
        return true;
    }

    /// <summary>Implicit upward widening to <see cref="NonNegativeDouble"/>.</summary>
    public static implicit operator NonNegativeDouble(PositiveDouble value) =>
        NonNegativeDouble.From(new PlainDouble(value.Value));

    /// <summary>Implicit upward widening to <see cref="FiniteDouble"/>.</summary>
    public static implicit operator FiniteDouble(PositiveDouble value) =>
        FiniteDouble.From(new PlainDouble(value.Value));

    /// <summary>Implicit upward widening to <see cref="PlainDouble"/>.</summary>
    public static implicit operator PlainDouble(PositiveDouble value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// Tier 1 floating-point refinement guaranteeing a closed unit-interval ratio in <c>[0.0, 1.0]</c>.
/// </summary>
[JsonConverter(typeof(UnitIntervalDoubleJsonConverter))]
public readonly record struct UnitIntervalDouble
{
    /// <summary>Zero unit-interval ratio (<c>0.0</c>).</summary>
    public static UnitIntervalDouble Zero { get; } = new(0.0d);

    /// <summary>Full unit-interval ratio (<c>1.0</c>).</summary>
    public static UnitIntervalDouble One { get; } = new(1.0d);

    /// <summary>Validated unit-interval ratio in <c>[0.0, 1.0]</c>.</summary>
    public double Value { get; }

    private UnitIntervalDouble(double value) => Value = value == 0.0d ? 0.0d : value;

    /// <summary>Refines <paramref name="input"/> into a <see cref="UnitIntervalDouble"/> or throws.</summary>
    public static UnitIntervalDouble From(PlainDouble input) =>
        TryFrom(input, out UnitIntervalDouble parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Expected finite ratio between 0.0 and 1.0.");

    /// <summary>Attempts to refine <paramref name="input"/> into a <see cref="UnitIntervalDouble"/>.</summary>
    public static bool TryFrom(PlainDouble input, out UnitIntervalDouble result)
    {
        if (!double.IsFinite(input.Value) || input.Value < 0.0d || input.Value > 1.0d)
        {
            result = default;
            return false;
        }

        result = new UnitIntervalDouble(input.Value);
        return true;
    }

    /// <summary>Clamps <paramref name="input"/> into <c>[0.0, 1.0]</c>; throws if non-finite.</summary>
    public static UnitIntervalDouble ClampFrom(FiniteDouble input) =>
        new(Math.Clamp(input.Value, 0.0d, 1.0d));

    /// <summary>Implicit upward widening to <see cref="NonNegativeDouble"/>.</summary>
    public static implicit operator NonNegativeDouble(UnitIntervalDouble value) =>
        NonNegativeDouble.From(new PlainDouble(value.Value));

    /// <summary>Implicit upward widening to <see cref="FiniteDouble"/>.</summary>
    public static implicit operator FiniteDouble(UnitIntervalDouble value) =>
        FiniteDouble.From(new PlainDouble(value.Value));

    /// <summary>Implicit upward widening to <see cref="PlainDouble"/>.</summary>
    public static implicit operator PlainDouble(UnitIntervalDouble value) => new(value.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}
