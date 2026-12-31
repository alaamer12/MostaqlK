using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Static compliance gate for Mobile Dual-Mode (ADR-0024 v2.1 §4): Play Store G2 manifest
/// hygiene, zero inline Arabic literals inside Android/iOS notification &amp; channel classes,
/// and push vendor SDK import isolation (<c>FLW-W05</c>).
/// </summary>
internal static partial class MobileStoreComplianceGate
{
    [GeneratedRegex(@"[\u0600-\u06FF]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ArabicCharPattern();

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:Firebase|Plugin\.Firebase|OneSignal|Microsoft\.Azure\.NotificationHubs)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PushVendorUsingPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate callback + repo root
    {
        VerifyStoreManifestCompliance(check, root);
        VerifyNoInlineNotificationArabic(check, root);
        VerifyPushSdkImportWall(check, root);
        VerifySelfTests(check);
    }

    private static void VerifyStoreManifestCompliance(Action<string, bool, string?> check, string root)
    {
        var storeManifest = Path.Combine(root, "apps", "mobile", "Platforms", "Android", "AndroidManifest.Store.xml");
        if (!File.Exists(storeManifest))
        {
            check("mobile/store-manifest-compliance: AndroidManifest.Store.xml exists", false, storeManifest);
            return;
        }

        var xml = File.ReadAllText(storeManifest);
        var forbidden = new[]
        {
            "FOREGROUND_SERVICE_SPECIAL_USE",
            "REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "foregroundServiceType=\"specialUse\"",
        };

        var hits = forbidden.Where(token => xml.Contains(token, StringComparison.OrdinalIgnoreCase)).ToList();
        check("mobile/store-manifest-compliance: Store manifest strips sideload-only Play-prohibited declarations",
            hits.Count == 0,
            $"forbiddenFound=[{string.Join(", ", hits)}]");
    }

    private static void VerifyNoInlineNotificationArabic(Action<string, bool, string?> check, string root)
    {
        string[] files =
        [
            "apps/mobile/Platforms/Android/AndroidNotificationChannels.cs",
            "apps/mobile/Platforms/Android/AndroidNotificationSender.cs",
            "apps/mobile/Platforms/Android/Background/PollForegroundService.cs",
            "apps/mobile/Platforms/iOS/IosNotificationSender.cs",
        ];

        int scanned = 0;
        var hits = new List<string>();
        foreach (var rel in files)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            scanned++;
            foreach (var line in File.ReadLines(path))
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("///", StringComparison.Ordinal)
                    || trimmed.StartsWith("*", StringComparison.Ordinal))
                {
                    continue;
                }

                if (ArabicCharPattern().IsMatch(line))
                {
                    hits.Add($"{rel}: {trimmed}");
                }
            }
        }

        check("mobile/no-inline-notification-arabic: scanned >= 3 notification/channel files", scanned >= 3, $"scanned={scanned}");
        check("mobile/no-inline-notification-arabic: zero inline Arabic literals (use Core/Languages/)",
            hits.Count == 0,
            string.Join(" | ", hits.Take(8)));
    }

    private static void VerifyPushSdkImportWall(Action<string, bool, string?> check, string root)
    {
        var hits = new List<string>();
        int scanned = 0;
        foreach (var top in new[] { "packages", "capabilities", "runtime", "apps/mobile" })
        {
            var dir = Path.Combine(root, top.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("PushAdapter.Android.cs", StringComparison.OrdinalIgnoreCase)
                    || rel.EndsWith("PushAdapter.iOS.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                foreach (var line in File.ReadLines(file))
                {
                    if (PushVendorUsingPattern().IsMatch(line))
                    {
                        hits.Add($"{rel}: {line.Trim()}");
                    }
                }
            }
        }

        check("mobile/push-sdk-import-wall: scanned >= 100 shared/mobile files", scanned >= 100, $"scanned={scanned}");
        check("mobile/push-sdk-import-wall: zero push vendor SDK imports outside PushAdapter.*.cs",
            hits.Count == 0,
            string.Join(" | ", hits.Take(8)));
    }

    private static void VerifySelfTests(Action<string, bool, string?> check)
    {
        check("mobile-gate self-test: detectors fire on planted violations",
            ArabicCharPattern().IsMatch("return \"إيقاف\";")
            && PushVendorUsingPattern().IsMatch("using Firebase.Messaging;"),
            "planted mobile gate patterns must fire");
    }
}
