using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Wire-format wall for the Telegram bot: the two machine-facing string formats
/// have exactly one origin each and may not be spelled anywhere else.
/// <list type="bullet">
/// <item><c>tg:*</c> callback payloads (the 64-byte-capped inline-keyboard wire
/// format) live only in <c>Core/TelegramCallbackCodec.cs</c> — keyboards must be
/// built through its encode helpers and inbound data decoded through
/// <see cref="TelegramCallbackCodec.Parse"/>, so encode/decode can never drift.</item>
/// <item>Slash-command literals (<c>"/start"</c>, <c>"/prefs"</c>, …) live only in
/// <c>Core/TelegramBotCommands.cs</c> — the command catalog that also feeds
/// <c>setMyCommands</c>. Callers pass raw tokens to
/// <c>TelegramBotCommands.Parse</c> and switch on <c>TelegramBotCommand</c>.</item>
/// </list>
/// Tests under <c>apps/telegram/tests/</c> are exempt: they legitimately carry wire
/// fixtures that prove the codecs round-trip.
/// </summary>
internal static partial class TelegramWireFormatGate
{
    private const string AllowedCallbackCodec = "apps/telegram/Core/TelegramCallbackCodec.cs";
    private const string AllowedCommandCatalog = "apps/telegram/Core/TelegramBotCommands.cs";
    private const string AllowedTestPrefix = "apps/telegram/tests/";

    // A string literal containing a tg:* callback payload fragment.
    [GeneratedRegex(@"[@$]*""[^""\n]*\btg:(src|cat|lang|next|ok|restart)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CallbackWirePattern();

    // An exact slash-command literal: "/start", "/prefs", … (quoted, nothing else inside).
    [GeneratedRegex(@"[@$]*""/(start|prefs|lang|pause|resume|stop|help)""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CommandLiteralPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string telegramDir = RepoPaths.TelegramPath(root);
        if (!Directory.Exists(telegramDir))
        {
            check("telegram-wire: apps/telegram exists", false, telegramDir);
            return;
        }

        int scanned = 0;
        var callbackViolations = new List<string>();
        var commandViolations = new List<string>();

        foreach (string file in Directory.EnumerateFiles(telegramDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith(AllowedTestPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scanned++;
            bool isCallbackCodec = string.Equals(rel, AllowedCallbackCodec, StringComparison.OrdinalIgnoreCase);
            bool isCommandCatalog = string.Equals(rel, AllowedCommandCatalog, StringComparison.OrdinalIgnoreCase);
            if (isCallbackCodec && isCommandCatalog)
            {
                continue;
            }

            int lineNumber = 0;
            foreach (string line in File.ReadLines(file))
            {
                lineNumber++;
                if (!isCallbackCodec && CallbackWirePattern().IsMatch(line))
                {
                    callbackViolations.Add($"{rel}:{lineNumber}");
                }

                if (!isCommandCatalog && CommandLiteralPattern().IsMatch(line))
                {
                    commandViolations.Add($"{rel}:{lineNumber}");
                }
            }
        }

        check("telegram-wire: scanned >= 15 apps/telegram source files",
            scanned >= 15,
            $"scanned={scanned}");

        check("telegram-wire: tg:* callback literals confined to TelegramCallbackCodec.cs",
            callbackViolations.Count == 0,
            $"violations=[{string.Join(", ", callbackViolations.Take(10))}]");

        check("telegram-wire: slash-command literals confined to TelegramBotCommands.cs",
            commandViolations.Count == 0,
            $"violations=[{string.Join(", ", commandViolations.Take(10))}]");
    }
}
