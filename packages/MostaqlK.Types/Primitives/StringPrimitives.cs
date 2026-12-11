using System.Text.Json.Serialization;

namespace MostaqlK.Types.Primitives;

/// <summary>
/// Tier 1 plain wrapper around any CLR <see langword="string"/> value (null coalesced to empty).
/// Permitted only inside <c>Primitives/</c>, Tier-2 Brand creation points, and explicit Boundaries.
/// </summary>
[JsonConverter(typeof(PlainStringJsonConverter))]
public readonly record struct PlainString
{
    /// <summary>Empty string instance.</summary>
    public static PlainString Empty { get; } = new(string.Empty);

    /// <summary>Raw underlying string value.</summary>
    public string Value { get; }

    /// <summary>Creates a <see cref="PlainString"/> from <paramref name="value"/>.</summary>
    public PlainString(string? value) => Value = value ?? string.Empty;

    /// <summary>Wraps a nullable raw <see langword="string"/> at a system boundary.</summary>
    public static PlainString From(string? value) => new(value);

    /// <summary>True when underlying text has zero characters.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    /// <summary>True when underlying text is empty or contains only whitespace.</summary>
    public bool IsNullOrWhiteSpace => string.IsNullOrWhiteSpace(Value);

    /// <summary>Character length of the underlying string (<c>0</c> for null/empty).</summary>
    public int Length => (Value ?? string.Empty).Length;

    /// <summary>Returns a <see cref="PlainString"/> with leading and trailing whitespace removed.</summary>
    public PlainString Trim() => new((Value ?? string.Empty).Trim());

    /// <summary>Converts to a <see cref="NonEmptyString"/> when non-blank, otherwise fails.</summary>
    public bool TryToNonEmpty(out NonEmptyString result) => NonEmptyString.TryFrom(this, out result);

    /// <summary>Exact ordinal comparison against <paramref name="other"/>.</summary>
    public bool EqualsOrdinal(PlainString other) =>
        string.Equals(Value ?? string.Empty, other.Value ?? string.Empty, StringComparison.Ordinal);

    /// <summary>Case-insensitive ordinal comparison against <paramref name="other"/>.</summary>
    public bool EqualsOrdinalIgnoreCase(PlainString other) =>
        string.Equals(Value ?? string.Empty, other.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    /// <summary>Joins a sequence of <see cref="PlainString"/> values with <paramref name="separator"/>.</summary>
    public static PlainString Join(PlainString separator, IEnumerable<PlainString> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new(string.Join(separator.ToString(), values.Select(static v => v.ToString())));
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// Tier 1 string refinement guaranteeing non-null, non-whitespace content.
/// </summary>
[JsonConverter(typeof(NonEmptyStringJsonConverter))]
public readonly record struct NonEmptyString
{
    /// <summary>Normalized non-blank string value.</summary>
    public string Value { get; }

    private NonEmptyString(string value) => Value = value;

    /// <summary>Upward total conversion to <see cref="PlainString"/>.</summary>
    public PlainString AsPlain() => new(Value ?? string.Empty);

    /// <summary>Validates that <paramref name="input"/> is non-blank and returns a <see cref="NonEmptyString"/>.</summary>
    public static NonEmptyString From(PlainString input)
    {
        if (!TryFrom(input, out NonEmptyString parsed))
        {
            throw new ArgumentException("String value must be non-blank.", nameof(input));
        }

        return parsed;
    }

    /// <summary>Attempts to refine <paramref name="input"/> into a <see cref="NonEmptyString"/>.</summary>
    public static bool TryFrom(PlainString input, out NonEmptyString result)
    {
        if (string.IsNullOrWhiteSpace(input.Value))
        {
            result = default;
            return false;
        }

        result = new NonEmptyString(input.Value);
        return true;
    }

    /// <summary>Checks whether <see cref="Value"/> matches <paramref name="pattern"/>.</summary>
    public bool Matches(System.Text.RegularExpressions.Regex pattern) =>
        pattern.IsMatch(Value ?? string.Empty);

    /// <summary>Implicit upward widening to <see cref="PlainString"/>.</summary>
    public static implicit operator PlainString(NonEmptyString value) => value.AsPlain();

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// Tier 1 string refinement guaranteeing non-blank, invariant-lowercase content.
/// Uses <see cref="StringComparer.Ordinal"/> semantics after invariant lowercasing.
/// </summary>
[JsonConverter(typeof(LowercaseStringJsonConverter))]
public readonly record struct LowercaseString
{
    /// <summary>Normalized non-blank lowercase string value.</summary>
    public string Value { get; }

    private LowercaseString(string value) => Value = value;

    /// <summary>Upward total conversion to <see cref="NonEmptyString"/>.</summary>
    public NonEmptyString AsNonEmpty() =>
        NonEmptyString.TryFrom(new PlainString(Value), out NonEmptyString nonEmpty)
            ? nonEmpty
            : throw new InvalidOperationException("LowercaseString is uninitialized.");

    /// <summary>Normalizes <paramref name="input"/> to invariant lowercase if non-blank; throws otherwise.</summary>
    public static LowercaseString FromNormalized(PlainString input)
    {
        if (!TryFromNormalized(input, out LowercaseString parsed))
        {
            throw new ArgumentException("Lowercase string value must be non-blank.", nameof(input));
        }

        return parsed;
    }

    /// <summary>Attempts to normalize <paramref name="input"/> to invariant lowercase when non-blank.</summary>
    public static bool TryFromNormalized(PlainString input, out LowercaseString result)
    {
        if (string.IsNullOrWhiteSpace(input.Value))
        {
            result = default;
            return false;
        }

        result = new LowercaseString(input.Value.ToLowerInvariant());
        return true;
    }

    /// <summary>Checks whether <paramref name="input"/> is already invariant lowercase without transforming it.</summary>
    public static bool TryFromExact(PlainString input, out LowercaseString result)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || !string.Equals(input.Value, input.Value.ToLowerInvariant(), StringComparison.Ordinal))
        {
            result = default;
            return false;
        }

        result = new LowercaseString(input.Value);
        return true;
    }

    /// <summary>Checks whether <see cref="Value"/> matches <paramref name="pattern"/>.</summary>
    public bool Matches(System.Text.RegularExpressions.Regex pattern) =>
        pattern.IsMatch(Value ?? string.Empty);

    /// <summary>Tests invariant ordinal equality with another <see cref="LowercaseString"/>.</summary>
    public bool EqualsOrdinal(LowercaseString other) =>
        string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <summary>Extracts the parent prefix before the last <paramref name="separator"/>, if present.</summary>
    public bool TrySliceBeforeLast(char separator, out LowercaseString prefix)
    {
        if (string.IsNullOrEmpty(Value))
        {
            prefix = default;
            return false;
        }

        int idx = Value.LastIndexOf(separator);
        if (idx <= 0)
        {
            prefix = default;
            return false;
        }

        prefix = new LowercaseString(Value[..idx]);
        return true;
    }

    /// <summary>Splits this lowercase value by <paramref name="separator"/> into segment strings.</summary>
    public IReadOnlyList<NonEmptyString> SplitSegments(char separator)
    {
        if (string.IsNullOrEmpty(Value))
        {
            return Array.Empty<NonEmptyString>();
        }

        string[] parts = Value.Split(separator, StringSplitOptions.RemoveEmptyEntries);
        var result = new NonEmptyString[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            result[i] = NonEmptyString.From(new PlainString(parts[i]));
        }

        return result;
    }

    /// <summary>Implicit upward widening to <see cref="PlainString"/>.</summary>
    public static implicit operator PlainString(LowercaseString value) => new(value.Value ?? string.Empty);

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// Tier 1 string refinement guaranteeing non-blank, invariant-uppercase content.
/// </summary>
[JsonConverter(typeof(UppercaseStringJsonConverter))]
public readonly record struct UppercaseString
{
    /// <summary>Normalized non-blank uppercase string value.</summary>
    public string Value { get; }

    private UppercaseString(string value) => Value = value;

    /// <summary>Normalizes <paramref name="input"/> to invariant uppercase if non-blank; throws otherwise.</summary>
    public static UppercaseString FromNormalized(PlainString input)
    {
        if (!TryFromNormalized(input, out UppercaseString parsed))
        {
            throw new ArgumentException("Uppercase string value must be non-blank.", nameof(input));
        }

        return parsed;
    }

    /// <summary>Attempts to normalize <paramref name="input"/> to invariant uppercase when non-blank.</summary>
    public static bool TryFromNormalized(PlainString input, out UppercaseString result)
    {
        if (string.IsNullOrWhiteSpace(input.Value))
        {
            result = default;
            return false;
        }

        result = new UppercaseString(input.Value.ToUpperInvariant());
        return true;
    }

    /// <summary>Checks whether <paramref name="input"/> is already invariant uppercase without transforming it.</summary>
    public static bool TryFromExact(PlainString input, out UppercaseString result)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || !string.Equals(input.Value, input.Value.ToUpperInvariant(), StringComparison.Ordinal))
        {
            result = default;
            return false;
        }

        result = new UppercaseString(input.Value);
        return true;
    }

    /// <summary>Checks whether <see cref="Value"/> matches <paramref name="pattern"/>.</summary>
    public bool Matches(System.Text.RegularExpressions.Regex pattern) =>
        pattern.IsMatch(Value ?? string.Empty);

    /// <summary>Implicit upward widening to <see cref="PlainString"/>.</summary>
    public static implicit operator PlainString(UppercaseString value) => new(value.Value ?? string.Empty);

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}
