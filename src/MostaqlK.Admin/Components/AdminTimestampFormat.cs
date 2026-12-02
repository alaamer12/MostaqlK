using System.Globalization;

namespace MostaqlK.Admin.Components;

/// <summary>
/// Timestamps the Admin renders. The server process has no user timezone: the container carries no
/// <c>TZ</c>, and the analytics contract stores and compares UTC everywhere, so a wall-clock
/// conversion would print a time nobody chose in a format nobody owns.
/// </summary>
public static class AdminTimestampFormat
{
    public const string UtcSuffix = " UTC";

    public static string Utc(this DateTimeOffset value)
        => value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + UtcSuffix;

    public static string? Utc(this DateTimeOffset? value)
        => value is null ? null : value.Value.Utc();

    public static string? Utc(this DateTime? value)
        => value is null ? null : new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)).Utc();
}
