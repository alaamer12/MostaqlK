namespace MostaqlK.Telegram.Core;

/// <summary>The closed set of slash commands the bot answers.</summary>
public enum TelegramBotCommand
{
    Start,
    Prefs,
    Lang,
    Pause,
    Resume,
    Stop,
    Help,
    Unknown,
}

/// <summary>
/// Parse-Don't-Validate boundary for slash commands: raw message tokens
/// (<c>/start</c>, <c>/start@MyBot</c>, any casing) become
/// <see cref="TelegramBotCommand"/> exactly once — the state machine never
/// compares command strings. Unknown or malformed tokens map to
/// <see cref="TelegramBotCommand.Unknown"/> so callers can answer with help.
/// </summary>
public static class TelegramBotCommands
{
    /// <summary>
    /// Parses the first whitespace-delimited token of a message. Accepts an
    /// optional leading <c>/</c> and an optional <c>@botname</c> mention suffix
    /// (group chats address commands to the bot that way); everything after the
    /// first space is ignored, matching Bot API command semantics.
    /// </summary>
    public static TelegramBotCommand Parse(string? commandToken)
    {
        if (string.IsNullOrWhiteSpace(commandToken))
        {
            return TelegramBotCommand.Unknown;
        }

        var span = commandToken.AsSpan().TrimStart('/');
        var mention = span.IndexOf('@');
        if (mention >= 0)
        {
            span = span[..mention];
        }

        if (span.Equals("start", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Start;
        }

        if (span.Equals("prefs", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Prefs;
        }

        if (span.Equals("lang", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Lang;
        }

        if (span.Equals("pause", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Pause;
        }

        if (span.Equals("resume", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Resume;
        }

        if (span.Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Stop;
        }

        if (span.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            return TelegramBotCommand.Help;
        }

        return TelegramBotCommand.Unknown;
    }
}
