using MostaqlK.Core.Formatting;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Notifications;

/// <summary>
/// Pure single-origin formatter for platform notification text payloads.
/// Shared by Android and iOS notification senders so title and description truncation
/// rules never drift across mobile platforms.
/// </summary>
public static class NotificationPayloadFormatter
{
    /// <summary>Maximum character count for an individual notification's description body.</summary>
    public static readonly PositiveInt MaxBodyLength = PositiveInt.From(PlainInt.From(200));

    /// <summary>
    /// Formats a single project's notification title and truncated body text.
    /// </summary>
    public static NotificationTextPayload FormatIndividual(PlainString title, PlainString description)
    {
        var truncatedBody = TextTruncator.Truncate(description, MaxBodyLength);
        return new NotificationTextPayload(title, truncatedBody);
    }
}

/// <summary>
/// Immutable formatted title/body pair ready for OS notification builders.
/// </summary>
public readonly record struct NotificationTextPayload(PlainString Title, PlainString Body);
