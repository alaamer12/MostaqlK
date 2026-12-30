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
        VerifyReactiveWiringContracts(check, root);
    }

    /// <summary>
    /// RX-12 (mobile-reactive-ui plan Layer C): static proof that every mobile data surface pairs
    /// its reactive subscriptions with a detach path, that <c>PipelineStoreBridge</c> is registered
    /// AND eagerly resolved in <c>MauiProgram.cs</c>, and that <c>HomePage.RefreshStats()</c> reads
    /// only snapshot fields — never direct repository count queries.
    /// </summary>
    private static void VerifyReactiveWiringContracts(Action<string, bool, string?> check, string root)
    {
        string mauiProgram = RepoPaths.MobilePath(root, "MauiProgram.cs");
        string mauiProgramText = File.Exists(mauiProgram) ? File.ReadAllText(mauiProgram) : string.Empty;
        check("rx12: MauiProgram registers PipelineStoreBridge as a singleton",
            mauiProgramText.Contains("AddSingleton<PipelineStoreBridge>", StringComparison.Ordinal),
            mauiProgram);
        check("rx12: MauiProgram eagerly resolves PipelineStoreBridge at startup",
            mauiProgramText.Contains("GetRequiredService<PipelineStoreBridge>()", StringComparison.Ordinal),
            mauiProgram);

        // (relative path under apps/mobile, subscribe token, detach token) — every reactive
        // subscription a surface adds MUST have its matching detach somewhere in the same file.
        (string Path, string Subscribe, string Detach)[] surfaces =
        [
            ("Features/Home/Views/HomePage.cs", "SnapshotUpdated +=", "SnapshotUpdated -="),
            ("Features/Projects/Views/ProjectsPage.cs", "_saved.Changed +=", "_saved.Changed -="),
            ("Features/Projects/Views/ProjectDetailsPage.cs", "ProjectEnriched +=", "ProjectEnriched -="),
            ("Features/More/Views/MorePage.cs", "HistoryChanged +=", "HistoryChanged -="),
            ("Features/More/Views/SavedPage.cs", "_saved.Changed +=", "_saved.Changed -="),
            ("Features/Notifications/Views/NotificationsPage.cs", "SnapshotUpdated +=", "SnapshotUpdated -="),
            ("Features/Profile/Views/ProfilePage.cs", "Subscribe<ProfileSnapshotRecorded>", "subscription.Dispose()"),
            ("Features/Search/Views/SearchPage.cs", "ProjectEnriched +=", "ProjectEnriched -="),
            ("UI/Sheets/SourceSwitcherSheet.cs", "SnapshotUpdated +=", "SnapshotUpdated -="),
            ("UI/Sheets/PipelineRadarSheet.cs", "Workers.CollectionChanged +=", "Workers.CollectionChanged -="),
        ];

        int scanned = 0;
        List<string> violations = [];
        foreach ((string rel, string subscribe, string detach) in surfaces)
        {
            string file = RepoPaths.MobilePath(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file))
            {
                violations.Add($"{rel}: missing file");
                continue;
            }

            scanned++;
            string text = File.ReadAllText(file);
            if (!text.Contains(subscribe, StringComparison.Ordinal))
            {
                violations.Add($"{rel}: missing subscription '{subscribe}'");
            }

            if (!text.Contains(detach, StringComparison.Ordinal))
            {
                violations.Add($"{rel}: missing detach '{detach}'");
            }
        }

        check("rx12: scanned >= 10 reactive mobile surfaces",
            scanned >= 10,
            $"scanned={scanned}");

        check("rx12: every mobile data surface pairs reactive subscriptions with detach/dispose",
            violations.Count == 0,
            string.Join(" | ", violations));

        string radarSheet = RepoPaths.MobilePath(root, "UI", "Sheets", "PipelineRadarSheet.cs");
        string radarText = File.Exists(radarSheet) ? File.ReadAllText(radarSheet) : string.Empty;
        check("rx12: PipelineRadarSheet detaches row/radar/viewModel event handlers on close",
            File.Exists(radarSheet)
            && radarText.Contains("r.PropertyChanged -= handler", StringComparison.Ordinal)
            && radarText.Contains("radar.SelectionChanged -= onRadarSelectionChanged", StringComparison.Ordinal)
            && radarText.Contains("radar.FocusedWorkerChanged -= onRadarFocusedWorkerChanged", StringComparison.Ordinal)
            && radarText.Contains("viewModel.PropertyChanged -= OnViewModelPropertyChanged", StringComparison.Ordinal),
            radarSheet);

        // The sheet's unsubscribe is returned as an Action consumed by MobileSheetService's
        // onClosed (fired from CleanupSession on Closed) — prove that wiring exists.
        string sheetService = RepoPaths.MobilePath(root, "UI", "Sheets", "MobileSheetService.cs");
        string sheetServiceText = File.Exists(sheetService) ? File.ReadAllText(sheetService) : string.Empty;
        check("rx12: MobileSheetService invokes the sheet's onClosed detach on Closed",
            sheetServiceText.Contains("OnClosed?.Invoke()", StringComparison.Ordinal),
            sheetService);

        // HomePage.RefreshStats() must paint ONLY from snapshot fields — extract its body and
        // prove no repository count/list query can regress into it.
        string homePage = RepoPaths.MobilePath(root, "Features", "Home", "Views", "HomePage.cs");
        string homeText = File.Exists(homePage) ? File.ReadAllText(homePage) : string.Empty;
        int start = homeText.IndexOf("private void RefreshStats()", StringComparison.Ordinal);
        int end = start < 0 ? -1 : homeText.IndexOf("\n    private ", start + 1, StringComparison.Ordinal);
        string statsBody = start >= 0 && end > start ? homeText[start..end] : string.Empty;
        check("rx12: HomePage.RefreshStats() reads snapshot fields only (no direct repository queries)",
            statsBody.Length > 0
            && !statsBody.Contains("_projects.", StringComparison.Ordinal)
            && !statsBody.Contains("CountDiscoveredSinceAsync", StringComparison.Ordinal)
            && !statsBody.Contains("CountTrackedAsync", StringComparison.Ordinal)
            && !statsBody.Contains("CountAddedTodayAsync", StringComparison.Ordinal)
            && !statsBody.Contains("GetRecentAsync", StringComparison.Ordinal),
            homePage);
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

        check("mobile-contracts: scanned >= 14 XAML files across Mobile + Maui.Shared",
            scanned >= 14,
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

        // Dual-track notification & background polling invariants (/notifications + /bugfree + /ff + /fc)
        string manifest = RepoPaths.MobilePath(root, "Platforms", "Android", "AndroidManifest.xml");
        string manifestText = File.Exists(manifest) ? File.ReadAllText(manifest) : string.Empty;
        check("mobile-contracts: AndroidManifest declares specialUse FGS + subtype property and PollJobService",
            File.Exists(manifest)
            && manifestText.Contains("specialUse", StringComparison.Ordinal)
            && manifestText.Contains("PROPERTY_SPECIAL_USE_FGS_SUBTYPE", StringComparison.Ordinal)
            && manifestText.Contains("PollJobService", StringComparison.Ordinal)
            && manifestText.Contains("BIND_JOB_SERVICE", StringComparison.Ordinal),
            manifest);

        string pollJob = RepoPaths.MobilePath(root, "Platforms", "Android", "Background", "PollJobService.cs");
        string pollJobText = File.Exists(pollJob) ? File.ReadAllText(pollJob) : string.Empty;
        check("mobile-contracts: PollJobService overrides OnStartJob/OnStopJob and routes through BoundedBackgroundCycle",
            File.Exists(pollJob)
            && pollJobText.Contains("override bool OnStartJob", StringComparison.Ordinal)
            && pollJobText.Contains("override bool OnStopJob", StringComparison.Ordinal)
            && pollJobText.Contains("BoundedBackgroundCycle.RunAsync", StringComparison.Ordinal)
            && !pollJobText.Contains("Task.Run(", StringComparison.Ordinal),
            pollJob);

        string boundedCycle = RepoPaths.MobilePath(root, "Services", "Background", "BoundedBackgroundCycle.cs");
        string boundedCycleText = File.Exists(boundedCycle) ? File.ReadAllText(boundedCycle) : string.Empty;
        check("mobile-contracts: BoundedBackgroundCycle enforces the /ff background-polling kill-switch via IMobileFeatureFacade",
            File.Exists(boundedCycle)
            && boundedCycleText.Contains("IMobileFeatureFacade", StringComparison.Ordinal)
            && boundedCycleText.Contains("IsPollingActive", StringComparison.Ordinal),
            boundedCycle);

        string pollFgs = RepoPaths.MobilePath(root, "Platforms", "Android", "Background", "PollForegroundService.cs");
        string pollFgsText = File.Exists(pollFgs) ? File.ReadAllText(pollFgs) : string.Empty;
        check("mobile-contracts: PollForegroundService and AndroidNotificationSender share AndroidNotificationChannels and Stop action persists pause",
            File.Exists(pollFgs)
            && pollFgsText.Contains("AndroidNotificationChannels.", StringComparison.Ordinal)
            && pollFgsText.Contains("PersistStoppedByUser()", StringComparison.Ordinal)
            && androidSenderText.Contains("AndroidNotificationChannels.", StringComparison.Ordinal),
            pollFgs);

        check("mobile-contracts: Android & iOS senders share NotificationPayloadFormatter (zero duplicate BuildIndividual)",
            androidSenderText.Contains("NotificationPayloadFormatter.FormatIndividual", StringComparison.Ordinal)
            && !androidSenderText.Contains("BuildIndividual(", StringComparison.Ordinal)
            && iosSenderText.Contains("NotificationPayloadFormatter.FormatIndividual", StringComparison.Ordinal)
            && !iosSenderText.Contains("BuildIndividual(", StringComparison.Ordinal),
            iosSender);

        check("mobile-contracts: IosNotificationSender sets ThreadIdentifier and Active InterruptionLevel",
            iosSenderText.Contains("ThreadIdentifier", StringComparison.Ordinal)
            && iosSenderText.Contains("UNNotificationInterruptionLevel.Active", StringComparison.Ordinal),
            iosSender);

        string iosController = RepoPaths.MobilePath(root, "Platforms", "iOS", "Background", "IosBackgroundPollController.cs");
        string iosControllerText = File.Exists(iosController) ? File.ReadAllText(iosController) : string.Empty;
        string androidController = RepoPaths.MobilePath(root, "Platforms", "Android", "Background", "AndroidBackgroundPollController.cs");
        string androidControllerText = File.Exists(androidController) ? File.ReadAllText(androidController) : string.Empty;
        check("mobile-contracts: IosBackgroundPollController cancels BGTaskScheduler on Stop and both controllers enforce the mobile background-polling flag",
            File.Exists(iosController)
            && iosControllerText.Contains("BGTaskScheduler.Shared.Cancel", StringComparison.Ordinal)
            && iosControllerText.Contains("CanUseBackgroundPolling", StringComparison.Ordinal)
            && File.Exists(androidController)
            && androidControllerText.Contains("CanUseBackgroundPolling", StringComparison.Ordinal)
            && bgRefreshText.Contains("CanUseBackgroundPolling", StringComparison.Ordinal),
            iosController);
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
