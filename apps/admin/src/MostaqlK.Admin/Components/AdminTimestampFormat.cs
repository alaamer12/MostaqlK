using System.Globalization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

/// <summary>
/// Timestamps the Admin renders. The server process has no user timezone: the container carries no
/// <c>TZ</c>, and the analytics contract stores and compares UTC everywhere, so a wall-clock
/// conversion would print a time nobody chose in a format nobody owns.
/// </summary>
public static class AdminTimestampFormat
{
    public const string UtcSuffix = " UTC";

    public static NonEmptyString Utc(this UtcTimestamp value) =>
        value.Primitive.Utc();

    public static NonEmptyString? Utc(this UtcTimestamp? value) =>
        value is null ? null : value.Value.Utc();

    public static NonEmptyString Utc(this UtcInstant value) =>
        Format(value.Value);

    public static NonEmptyString? Utc(this UtcInstant? value) =>
        value is null ? null : value.Value.Utc();

    private static NonEmptyString Format(DateTimeOffset value) =>
        NonEmptyString.From(PlainString.From(value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + UtcSuffix));
}
