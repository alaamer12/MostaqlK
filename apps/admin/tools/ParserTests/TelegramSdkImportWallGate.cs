using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// SDK wall for the Telegram bot: <c>using Telegram.Bot</c> may appear ONLY inside
/// <c>apps/telegram/Infrastructure/Telegram/</c> — the single transport adapter that owns
/// the vendor boundary. Core/Application/Hosting/Ports must stay vendor-free so the
/// state machine, policies, and formatter remain Ring-1 pure and testable with fakes.
/// </summary>
internal static partial class TelegramSdkImportWallGate
{
    private const string AllowedPrefix = "apps/telegram/Infrastructure/Telegram/";

    [GeneratedRegex(@"^\s*using\s+Telegram\.Bot\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TelegramBotUsingPattern();

    [GeneratedRegex(@"^\s*using\s+Telegram\b(?!\.Bot\b)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TelegramNonSdkUsingPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string telegramDir = RepoPaths.TelegramPath(root);
        if (!Directory.Exists(telegramDir))
        {
            check("telegram-wall: apps/telegram exists", false, telegramDir);
            return;
        }

        int scanned = 0;
        var sdkViolations = new List<string>();
        var nonSdkUsings = new List<string>();

        foreach (string file in Directory.EnumerateFiles(telegramDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scanned++;
            bool inAllowed = rel.StartsWith(AllowedPrefix, StringComparison.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(file))
            {
                if (TelegramBotUsingPattern().IsMatch(line) && !inAllowed)
                {
                    sdkViolations.Add(rel);
                }

                if (TelegramNonSdkUsingPattern().IsMatch(line))
                {
                    nonSdkUsings.Add($"{rel}: {line.Trim()}");
                }
            }
        }

        check("telegram-wall: scanned >= 15 apps/telegram source files",
            scanned >= 15,
            $"scanned={scanned}");

        check("telegram-wall: using Telegram.Bot confined to Infrastructure/Telegram/",
            sdkViolations.Count == 0,
            $"violations=[{string.Join(", ", sdkViolations.Distinct())}]");

        check("telegram-wall: no bare 'using Telegram.*' outside the SDK adapter",
            nonSdkUsings.Count == 0,
            string.Join(" | ", nonSdkUsings.Take(10)));

        // The vendor package may be referenced by the app csproj and its test project only.
        string appDir = RepoPaths.TelegramPath(root);
        var allowedCsproj = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(appDir, "MostaqlK.Telegram.csproj"),
        };
        var packageViolations = new List<string>();
        foreach (string csproj in Directory.EnumerateFiles(appDir, "*.csproj", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, csproj).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool referencesSdk = File.ReadLines(csproj)
                .Any(line => line.Contains("Telegram.Bot", StringComparison.OrdinalIgnoreCase));
            if (referencesSdk && !allowedCsproj.Contains(csproj))
            {
                packageViolations.Add(rel);
            }
        }

        check("telegram-wall: Telegram.Bot PackageReference only in MostaqlK.Telegram.csproj",
            packageViolations.Count == 0,
            $"violations=[{string.Join(", ", packageViolations)}]");
    }
}
