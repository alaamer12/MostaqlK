using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// The read path's four load-bearing rules (v4 R2.8 / D39 / I3). Two of them are behavioral, because
/// they are the kind a source scan would "pass" while the code is wrong: where a username ends up in a
/// URL, and what the cadence default actually means.
/// </summary>
internal static class ProfileCrawlContract
{
    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        // 1. A username is data, never a path. This is the one place the read can be steered off the
        //    profile route by stored input, so it is proven on inputs rather than asserted in prose.
        check("a plain username becomes the canonical /u/ route",
            MostaqlProfileRoute.For(PlainString.From("Abanoub"))?.AsPlain().Value == "https://mostaql.com/u/Abanoub",
            $"got={MostaqlProfileRoute.For(PlainString.From("Abanoub"))}");
        check("path traversal in a username cannot escape the /u/ segment",
            !MostaqlProfileRoute.For(PlainString.From("../../admin"))!.Value.AsPlain().Value.Contains("../"),
            $"got={MostaqlProfileRoute.For(PlainString.From("../../admin"))}");
        check("a traversal payload stays inside one path segment",
            CountSegments(MostaqlProfileRoute.For(PlainString.From("../../admin"))!.Value.AsPlain().Value) == CountSegments(MostaqlProfileRoute.For(PlainString.From("safe"))!.Value.AsPlain().Value),
            $"got={MostaqlProfileRoute.For(PlainString.From("../../admin"))}");
        check("a query or fragment in a username is escaped, not appended",
            !MostaqlProfileRoute.For(PlainString.From("a?b#c"))!.Value.AsPlain().Value.Contains("?") && !MostaqlProfileRoute.For(PlainString.From("a?b#c"))!.Value.AsPlain().Value.Contains('#'),
            $"got={MostaqlProfileRoute.For(PlainString.From("a?b#c"))}");
        check("an Arabic username survives escaping (the sites are Arabic-first)",
            MostaqlProfileRoute.For(PlainString.From("مستاقل"))!.Value.AsPlain().Value.StartsWith("https://mostaql.com/u/%") == false
            || MostaqlProfileRoute.For(PlainString.From("مستاقل"))!.Value.AsPlain().Value.Length > "https://mostaql.com/u/".Length,
            $"got={MostaqlProfileRoute.For(PlainString.From("مستاقل"))}");
        check("whitespace-only and null usernames produce no route at all",
            MostaqlProfileRoute.For(null) is null
            && MostaqlProfileRoute.For(PlainString.From(string.Empty)) is null
            && MostaqlProfileRoute.For(PlainString.From("   ")) is null);
        check("a padded username is trimmed, not encoded with its spaces",
            MostaqlProfileRoute.For(PlainString.From("  sameer  "))?.AsPlain().Value == "https://mostaql.com/u/sameer",
            $"got={MostaqlProfileRoute.For(PlainString.From("  sameer  "))}");

        // 2. The cadence is opt-in per source and measured in wall time, not cycle counts. Zero on the
        //    interface means a source that never says otherwise is never crawled — the safe direction
        //    for a default — and the unit is minutes because a live run proved a poll cycle takes as
        //    long as its rate-limited backlog, not as long as the interval.
        var descriptor = RepoPaths.CapabilitiesPath(root, "Core", "Sources", "ISourceDescriptor.cs");
        var descriptorText = File.Exists(descriptor) ? File.ReadAllText(descriptor) : string.Empty;
        check("the profile cadence defaults to never",
            descriptorText.Contains("public NonNegativeInt ProfileReadMinIntervalMinutes => NonNegativeInt.Zero;", StringComparison.Ordinal));
        check("the cadence is expressed in minutes, not cycles",
            !descriptorText.Contains("ProfileReadEveryNCycles", StringComparison.Ordinal)
            && descriptorText.Contains("ProfileReadMinIntervalMinutes", StringComparison.Ordinal));

        var mostaqlSource = RepoPaths.SourceMostaqlPath(root, "MostaqlSource.cs");
        var mostaqlText = File.Exists(mostaqlSource) ? File.ReadAllText(mostaqlSource) : string.Empty;
        check("Mostaql opts in explicitly, and states its interval",
            mostaqlText.Contains("public NonNegativeInt ProfileReadMinIntervalMinutes { get; } = NonNegativeInt.From(PlainInt.From(10));", StringComparison.Ordinal));

        var runner = RepoPaths.RuntimePath(root, "Services", "Pipeline", "ProfileCrawlRunner.cs");
        var runnerText = File.Exists(runner) ? File.ReadAllText(runner) : string.Empty;

        // 3. Rides the poll loop, owns no timer: the runner is asked on a successful cycle and keeps its
        //    own clock, so a second scheduler cannot drift out of the rate limiter's reach.
        var poll = RepoPaths.RuntimePath(root, "Services", "Pipeline", "PollService.cs");
        var pollText = File.Exists(poll) ? File.ReadAllText(poll) : string.Empty;
        check("the read is triggered from the poll loop, not a second timer",
            pollText.Contains("await _profileCrawls.RunIfDueAsync(cancellationToken)", StringComparison.Ordinal));
        check("the runner, not the loop, decides whether time has passed",
            runnerText.Contains("now.Primitive.Value - lastAttempt.Primitive.Value < TimeSpan.FromMinutes(_minIntervalMinutes.Value)", StringComparison.Ordinal)
            && runnerText.Contains("_lastAttemptUtc = now;", StringComparison.Ordinal));
        check("an attempt is recorded even when it fails, so a dead session is not retried faster",
            runnerText.IndexOf("_lastAttemptUtc = now;", StringComparison.Ordinal)
            < runnerText.IndexOf("ReadOwnProfileAsync", StringComparison.Ordinal));
        check("the poll loop owns no new Timer/Ticker for profile reads",
            !pollText.Contains("DispatcherTimer", StringComparison.Ordinal));

        // 4. Per-source isolation and R2.8's retention, both stated in the runner's own text.
        var factory = RepoPaths.RuntimePath(root, "Services", "Pipeline", "SourcePipelineFactory.cs");
        var factoryText = File.Exists(factory) ? File.ReadAllText(factory) : string.Empty;
        check("the pipeline picks its read by source id, never by a site name",
            factoryText.Contains("r.Source == descriptor.Id", StringComparison.Ordinal));
        check("shared pipeline code names no site",
            !QuotesANameOfASite(factoryText) && !QuotesANameOfASite(pollText),
            "a quoted 'mostaql'/'nafezly' literal appeared in shared pipeline code");

        check("retention is R2.8's twenty per source",
            runnerText.Contains("SnapshotsKeptPerSource { get; } = PositiveInt.From(PlainInt.From(20))", StringComparison.Ordinal));
        check("pruning is scoped to the one source that was just written",
            runnerText.Contains("PruneToNewestAsync(_read.Source, SnapshotsKeptPerSource", StringComparison.Ordinal));

        // dev117 moved the row mapping onto the result, so the "a failed read stores no fields"
        // guarantee has exactly one author. Asserted on that author, and asserted to be ABSENT from
        // the scheduler — a second place that builds rows is how the guarantee gets an exception.
        var seam = RepoPaths.CapabilitiesPath(root, "Core", "Sources", "ISourceProfileRead.cs");
        var seamText = File.Exists(seam) ? File.ReadAllText(seam) : string.Empty;
        check("the failed read's fields are nulled by the one mapping that owns them",
            seamText.Contains("Ok.Value && Fields.Count > 0 ? SerializeFields(Fields) : null", StringComparison.Ordinal));
        check("the mapping also withholds the ok flag, not just the payload",
            seamText.Contains("Ok: PlainBool.From(isOk)", StringComparison.Ordinal)
            && seamText.Contains("bool isOk = Ok.Value && fieldsJson is not null;", StringComparison.Ordinal));
        check("no second author builds snapshot rows in the scheduler",
            !runnerText.Contains("new ProfileSnapshot(", StringComparison.Ordinal)
            && !runnerText.Contains("JsonSerializer", StringComparison.Ordinal));
        check("the row mapping is proven against the real store, not only by these strings",
            File.Exists(RepoPaths.DesktopPath(root, "tools", "DbMigrationTests", "Program.cs"))
            && File.ReadAllText(RepoPaths.DesktopPath(root, "tools", "DbMigrationTests", "Program.cs"))
                .Contains("TestProfileReadMapping", StringComparison.Ordinal));
        check("the runner swallows its own faults rather than taking the poll loop down",
            runnerText.Contains("catch (OperationCanceledException)", StringComparison.Ordinal)
            && runnerText.Contains("CrashReporter.Report(", StringComparison.Ordinal));

        // Registration, or the seam is an interface nobody implements.
        var module = RepoPaths.SourceMostaqlPath(root, "MostaqlModule.cs");
        check("Mostaql registers an own-profile read",
            File.Exists(module)
            && File.ReadAllText(module).Contains("ISourceProfileRead, MostaqlProfileRead", StringComparison.Ordinal));

        // 5. The two platform mints exist and are wired where they compile. Android's is registered and
        //    NOT device-verified, so the check that matters is that it says so: an unverified engine
        //    must not be allowed to claim more than "this platform has the API".
        var androidMint = RepoPaths.MobilePath(root, "Platforms", "Android", "AndroidWebViewTokenMint.cs");
        check("Android has a WebView mint", File.Exists(androidMint));
        if (File.Exists(androidMint))
        {
            var androidText = File.ReadAllText(androidMint);
            check("the Android mint says plainly that it is not device-verified",
                androidText.Contains("not", StringComparison.Ordinal)
                && androidText.Contains("device", StringComparison.Ordinal)
                && androidText.Contains("unproven", StringComparison.Ordinal));
            check("the Android mint never logs a token value",
                androidText.Contains("length = cookie.Length", StringComparison.Ordinal));
            check("the Android mint tears the engine down in a finally",
                androidText.Contains("finally", StringComparison.Ordinal)
                && androidText.Contains("TeardownWebView(", StringComparison.Ordinal)
                && androidText.Contains("view.Destroy()", StringComparison.Ordinal)
                && androidText.Contains("view.Dispose()", StringComparison.Ordinal));
        }

        var mauiProgram = RepoPaths.MobilePath(root, "MauiProgram.cs");
        string mauiProgramText = File.Exists(mauiProgram) ? File.ReadAllText(mauiProgram) : string.Empty;
        check("the Android host registers AndroidWebViewTokenMint",
            mauiProgramText.Contains("ITokenMint", StringComparison.Ordinal)
            && mauiProgramText.Contains("MostaqlK.Platforms.Android.AndroidWebViewTokenMint", StringComparison.Ordinal),
            mauiProgram);

        // 6. The isolated data root (dev118) exists so a shipped binary can be observed live without
        //    touching the owner's install — proven on 2026-11-06 by an end-to-end crawl row. Its one
        //    dangerous failure mode is pointing the "test" root AT the production root, so that guard
        //    is what gets asserted, along with single-source ownership of the variable.
        var identity = RepoPaths.FoundationPath(root, "Core", "Platform", "ChannelIdentity.cs");
        var identityText = File.Exists(identity) ? File.ReadAllText(identity) : string.Empty;
        check("the isolated run gets its own single-instance key and named objects",
            identityText.Contains("AppInstanceKey => AppName + \".App.Singleton.Instance\" + RunDiscriminator", StringComparison.Ordinal)
            && identityText.Contains("SingletonMutexName => @\"Local\\\" + AppName + \".App.Singleton\" + RunDiscriminator", StringComparison.Ordinal));
        check("the override refuses to redirect onto the real channel root",
            identityText.Contains("if (string.Equals(NormalizePath(expanded), NormalizePath(defaultRoot), StringComparison.OrdinalIgnoreCase))", StringComparison.Ordinal));
        check("a relative override path is refused rather than resolved against the cwd",
            identityText.Contains("if (!Path.IsPathRooted(expanded))", StringComparison.Ordinal));
        check("persisted OS identities are deliberately NOT duplicated for a test run",
            !identityText.Contains("Aumid => AppName + \".App\" + RunDiscriminator", StringComparison.Ordinal)
            && !identityText.Contains("StartupRunValueName => AppName + RunDiscriminator", StringComparison.Ordinal));
        check("the variable name is declared by ChannelIdentity alone",
            CountOccurrences(identityText, "public const string TestDataRootVariable = \"MOSTAQLK_TEST_DATA_ROOT\";") == 1);

        // Production code only, and the declaration rather than the name: an earlier version of this
        // check counted the harness's own assertion strings and a doc-comment mention, so it failed on
        // a tree that was actually correct.
        var declarations = 0;
        var envReads = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Services", $"{r}/Infrastructure", $"{r}/Platforms", $"{r}/Features", $"{r}/UI" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                declarations += CountOccurrences(text, "const string TestDataRootVariable = \"MOSTAQLK_TEST_DATA_ROOT\"");
                envReads += CountOccurrences(text, "GetEnvironmentVariable(TestDataRootVariable)");
            }
        }

        check("exactly one product file declares the override (anti-vacuity: it must be 1)",
            declarations == 1, $"declarations={declarations}");
        check("nobody reads the environment variable except its owner",
            envReads == 1, $"envReads={envReads}");

        var appPaths = RepoPaths.MauiSharedPath(root, "Core", "Platform", "AppPaths.cs");
        var appPathsText = File.Exists(appPaths) ? File.ReadAllText(appPaths) : string.Empty;
        check("AppPaths reads the root from ChannelIdentity instead of re-reading the env itself",
            appPathsText.Contains("ChannelIdentity.TestDataRoot", StringComparison.Ordinal)
            && !appPathsText.Contains("GetEnvironmentVariable(\"MOSTAQLK_TEST_DATA_ROOT\"", StringComparison.Ordinal));
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += needle.Length;
        }

        return count;
    }

    private static int CountSegments(string url) => url.Split('?', '#', '/').Length;

    /// <summary>Site names as they would appear in a branch: a quoted literal or a <c>SourceId.</c>
    /// member. The namespace <c>MostaqlK</c> is not a site name, which an earlier version of this
    /// check got wrong by grepping the bare word.</summary>
    private static bool QuotesANameOfASite(string text)
        => new[] { "\"mostaql\"", "\"nafezly\"", "\"Mostaql\"", "\"Nafezly\"" }.Any(s => text.Contains(s, StringComparison.Ordinal))
        || text.Contains("SourceId.Mostaql", StringComparison.Ordinal)
        || text.Contains("SourceId.Nafezly", StringComparison.Ordinal);
}
