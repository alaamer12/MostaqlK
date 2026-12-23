using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Environment SSOT wall for the Telegram bot: raw environment access
/// (<c>Environment.GetEnvironmentVariable</c>, <c>SetEnvironmentVariable</c>,
/// <c>AddEnvironmentVariables</c>) may appear ONLY inside
/// <c>apps/telegram/Configuration/TelegramEnvironment.cs</c> — the single seam that
/// owns .env layering, precedence, and boot validation. Tests may toggle
/// <c>MOSTAQLK_FF_*</c> overrides under <c>apps/telegram/tests/</c>.
/// </summary>
internal static partial class TelegramEnvSeamGate
{
    private const string AllowedSeam = "apps/telegram/Configuration/TelegramEnvironment.cs";
    private const string AllowedTestPrefix = "apps/telegram/tests/";

    [GeneratedRegex(@"Environment\.(Get|Set)EnvironmentVariable", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex EnvAccessPattern();

    [GeneratedRegex(@"AddEnvironmentVariables\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex EnvConfigPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string telegramDir = RepoPaths.TelegramPath(root);
        if (!Directory.Exists(telegramDir))
        {
            check("telegram-env: apps/telegram exists", false, telegramDir);
            return;
        }

        int scanned = 0;
        var violations = new List<string>();

        foreach (string file in Directory.EnumerateFiles(telegramDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scanned++;
            if (string.Equals(rel, AllowedSeam, StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith(AllowedTestPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int lineNumber = 0;
            foreach (string line in File.ReadLines(file))
            {
                lineNumber++;
                if (EnvAccessPattern().IsMatch(line) || EnvConfigPattern().IsMatch(line))
                {
                    violations.Add($"{rel}:{lineNumber}");
                }
            }
        }

        check("telegram-env: scanned >= 15 apps/telegram source files",
            scanned >= 15,
            $"scanned={scanned}");

        check("telegram-env: raw env access confined to Configuration/TelegramEnvironment.cs",
            violations.Count == 0,
            $"violations=[{string.Join(", ", violations.Take(10))}]");
    }
}
