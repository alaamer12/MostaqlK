using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ParserTests;

/// <summary>
/// Mobile and cross-platform runtime contracts gate enforcing invariants uncovered by the
/// 2026-12-18 audit: XAML duplicate AutomationIds, nested CollectionView-in-ScrollView,
/// iOS/Android background &amp; notification safety, cross-platform icon asset loading,
/// fail-closed feature-flag XAML defaults, and fail-closed tooling gates.
/// </summary>
internal static partial class MobileContractsGate
{
    [GeneratedRegex(@"AutomationId\s*=\s*""([^""{][^""]*)""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StaticAutomationIdPattern();

    [GeneratedRegex(@"PendingIntent\.GetActivity\([^,]+,\s*0\s*,", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ZeroRequestCodePendingIntentPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        VerifyMobileAndSharedXaml(check, root);
        VerifyPlatformRuntimeContracts(check, root);
        VerifyIconAndFlagContracts(check, root);
        VerifyToolingFailClosedContracts(check, root);
    }

    private static void VerifyMobileAndSharedXaml(Action<string, bool, string?> check, string root)
    {
        string[] xamlRoots =
        [
            RepoPaths.MobilePath(root),
            RepoPaths.MauiSharedPath(root),
        ];

        int scanned = 0;
        List<string> duplicateAutomationIds = [];
        List<string> nestedCollectionViews = [];

        foreach (string dir in xamlRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.xaml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);

                // 1. Duplicate static AutomationId within the same XAML file.
                Dictionary<string, int> seenIds = new(StringComparer.Ordinal);
                foreach (Match match in StaticAutomationIdPattern().Matches(text))
                {
                    string id = match.Groups[1].Value;
                    seenIds[id] = seenIds.TryGetValue(id, out int count) ? count + 1 : 1;
                }

                foreach (KeyValuePair<string, int> kv in seenIds.Where(static kv => kv.Value > 1))
                {
                    duplicateAutomationIds.Add($"{rel}: {kv.Key} (x{kv.Value})");
                }

                // 2. <CollectionView> nested inside <ScrollView>.
                try
                {
                    XDocument doc = XDocument.Parse(text);
                    foreach (XElement cv in doc.Descendants().Where(static e => e.Name.LocalName == "CollectionView"))
                    {
                        if (cv.Ancestors().Any(static a => a.Name.LocalName == "ScrollView"))
                        {
                            nestedCollectionViews.Add(rel);
                            break;
                        }
                    }
                }
                catch (System.Xml.XmlException ex)
                {
                    nestedCollectionViews.Add($"{rel} (invalid XML: {ex.Message})");
                }
            }
        }

        check("mobile-contracts: scanned >= 15 XAML files across Mobile + Maui.Shared",
            scanned >= 15,
            $"scanned={scanned}");

        check("mobile-contracts: zero duplicate static AutomationIds within any Mobile/Maui.Shared XAML file",
            duplicateAutomationIds.Count == 0,
            string.Join(" | ", duplicateAutomationIds));

        check("mobile-contracts: zero <CollectionView> nested inside <ScrollView> in Mobile/Maui.Shared XAML",
            nestedCollectionViews.Count == 0,
            string.Join(" | ", nestedCollectionViews));
    }

    private static void VerifyPlatformRuntimeContracts(Action<string, bool, string?> check, string root)
    {
        string bgRefresh = RepoPaths.MobilePath(root, "Platforms", "iOS", "Background", "BgAppRefresh.cs");
        string bgRefreshText = File.Exists(bgRefresh) ? File.ReadAllText(bgRefresh) : string.Empty;
        check("mobile-contracts: BgAppRefresh does not use [ModuleInitializer] before SetHostChannel/UIApplication",
            File.Exists(bgRefresh) && !bgRefreshText.Contains("[ModuleInitializer]", StringComparison.Ordinal),
            bgRefresh);

        string appDelegate = RepoPaths.MobilePath(root, "Platforms", "iOS", "AppDelegate.cs");
        string appDelegateText = File.Exists(appDelegate) ? File.ReadAllText(appDelegate) : string.Empty;
        check("mobile-contracts: AppDelegate retains a strong field for UNUserNotificationCenter.Delegate",
            File.Exists(appDelegate)
            && !appDelegateText.Contains("UNUserNotificationCenter.Current.Delegate = new ", StringComparison.Ordinal),
            appDelegate);

        string iosSender = RepoPaths.MobilePath(root, "Platforms", "iOS", "IosNotificationSender.cs");
        string iosSenderText = File.Exists(iosSender) ? File.ReadAllText(iosSender) : string.Empty;
        check("mobile-contracts: IosNotificationSender does not read UIApplication.SharedApplication.ApplicationState off-thread",
            File.Exists(iosSender)
            && !iosSenderText.Contains("UIApplication.SharedApplication.ApplicationState", StringComparison.Ordinal),
            iosSender);

        string androidSender = RepoPaths.MobilePath(root, "Platforms", "Android", "AndroidNotificationSender.cs");
        string androidSenderText = File.Exists(androidSender) ? File.ReadAllText(androidSender) : string.Empty;
        check("mobile-contracts: AndroidNotificationSender uses unique PendingIntent requestCode (never literal 0)",
            File.Exists(androidSender) && !ZeroRequestCodePendingIntentPattern().IsMatch(androidSenderText),
            androidSender);
    }

    private static void VerifyIconAndFlagContracts(Action<string, bool, string?> check, string root)
    {
        string appIconExt = RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "AppIcon", "AppIconGlyphExtensions.cs");
        string appIconExtText = File.Exists(appIconExt) ? File.ReadAllText(appIconExt) : string.Empty;
        check("mobile-contracts: AppIconGlyphExtensions guards .scale-200.png behind CurrentPlatform.IsWindows",
            File.Exists(appIconExt)
            && appIconExtText.Contains("CurrentPlatform.IsWindows", StringComparison.Ordinal)
            && appIconExtText.Contains("AppIconGlyph.Smartphone => \"icon_smartphone\"", StringComparison.Ordinal),
            appIconExt);

        string smartphoneSvg = RepoPaths.MauiSharedPath(root, "Resources", "Images", "icon_smartphone.svg");
        check("mobile-contracts: icon_smartphone.svg asset exists for AppIconGlyph.Smartphone",
            File.Exists(smartphoneSvg),
            smartphoneSvg);

        string sourceGlyph = RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "SourceRail", "SourceGlyphImage.cs");
        string sourceGlyphText = File.Exists(sourceGlyph) ? File.ReadAllText(sourceGlyph) : string.Empty;
        check("mobile-contracts: SourceGlyphImage guards .scale-200.png behind CurrentPlatform.IsWindows",
            File.Exists(sourceGlyph) && sourceGlyphText.Contains("CurrentPlatform.IsWindows", StringComparison.Ordinal),
            sourceGlyph);

        string featureVisible = RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "FeatureVisibleExtension.cs");
        string featureVisibleText = File.Exists(featureVisible) ? File.ReadAllText(featureVisible) : string.Empty;
        check("mobile-contracts: FeatureVisibleExtension.Fallback defaults fail-closed (false)",
            File.Exists(featureVisible)
            && featureVisibleText.Contains("public bool Fallback { get; set; } = false;", StringComparison.Ordinal),
            featureVisible);
    }

    private static void VerifyToolingFailClosedContracts(Action<string, bool, string?> check, string root)
    {
        string auditProgram = RepoPaths.DesktopPath(root, "tools", "ErrorHandlingAudit", "Program.cs");
        string auditText = File.Exists(auditProgram) ? File.ReadAllText(auditProgram) : string.Empty;
        check("mobile-contracts: ErrorHandlingAudit does not unconditionally return 0",
            File.Exists(auditProgram)
            && auditText.Contains("return 1;", StringComparison.Ordinal)
            && auditText.Contains("B-SwallowedCatch", StringComparison.Ordinal),
            auditProgram);

        string gateScript = Path.Combine(root, "tools", "quality-gate.ps1");
        string gateText = File.Exists(gateScript) ? File.ReadAllText(gateScript) : string.Empty;
        check("mobile-contracts: quality-gate.ps1 -FormatChanged collects XAML files independently of *.cs",
            File.Exists(gateScript)
            && gateText.Contains("$allChanged", StringComparison.Ordinal),
            gateScript);
    }
}
