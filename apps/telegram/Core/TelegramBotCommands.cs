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
    Filter,
    Help,
    Unknown,
}

/// <summary>
/// One entry of the command catalog: the typed command plus its Bot API wire name
/// (<c>start</c>, <c>prefs</c>, …). <see cref="TelegramBotCommands.Catalog"/> is the
/// single origin for both inbound parsing and the <c>setMyCommands</c> menu
/// registration — a command can never drift between the two.
/// </summary>
public sealed record TelegramBotCommandInfo(TelegramBotCommand Command, string WireName);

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
    /// Every registrable command (excludes <see cref="TelegramBotCommand.Unknown"/>).
    /// Order is the display order in the client's command menu.
    /// </summary>
    public static readonly IReadOnlyList<TelegramBotCommandInfo> Catalog =
    [
        new(TelegramBotCommand.Start, "start"),
        new(TelegramBotCommand.Prefs, "prefs"),
        new(TelegramBotCommand.Lang, "lang"),
        new(TelegramBotCommand.Pause, "pause"),
        new(TelegramBotCommand.Resume, "resume"),
        new(TelegramBotCommand.Stop, "stop"),
        new(TelegramBotCommand.Filter, "filter"),
        new(TelegramBotCommand.Help, "help"),
    ];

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

        foreach (var info in Catalog)
        {
            if (span.Equals(info.WireName, StringComparison.OrdinalIgnoreCase))
            {
                return info.Command;
            }
        }

        return TelegramBotCommand.Unknown;
    }
}
