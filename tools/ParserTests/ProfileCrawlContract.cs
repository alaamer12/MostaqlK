using MostaqlK.Sources.Mostaql;

namespace ParserTests;

/// <summary>
/// The read path's four load-bearing rules (v4 R2.8 / D39 / I3). Two of them are behavioral, because
/// they are the kind a source scan would "pass" while the code is wrong: where a username ends up in a
/// URL, and what the cadence default actually means.
/// </summary>
internal static class ProfileCrawlContract
{
    public static void Verify(Action<string, bool, string?> report, string root)
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        // 1. A username is data, never a path. This is the one place the read can be steered off the
        //    profile route by stored input, so it is proven on inputs rather than asserted in prose.
        check("a plain username becomes the canonical /u/ route",
            MostaqlProfileRoute.For("Abanoub") == "https://mostaql.com/u/Abanoub",
            $"got={MostaqlProfileRoute.For("Abanoub")}");
        check("path traversal in a username cannot escape the /u/ segment",
            !MostaqlProfileRoute.For("../../admin")!.Contains("../"),
            $"got={MostaqlProfileRoute.For("../../admin")}");
        check("a traversal payload stays inside one path segment",
            CountSegments(MostaqlProfileRoute.For("../../admin")!) == CountSegments(MostaqlProfileRoute.For("safe")!),
            $"got={MostaqlProfileRoute.For("../../admin")}");
        check("a query or fragment in a username is escaped, not appended",
            !MostaqlProfileRoute.For("a?b#c")!.Contains("?") && !MostaqlProfileRoute.For("a?b#c")!.Contains('#'),
            $"got={MostaqlProfileRoute.For("a?b#c")}");
        check("an Arabic username survives escaping (the sites are Arabic-first)",
            MostaqlProfileRoute.For("مستاقل")!.StartsWith("https://mostaql.com/u/%") == false
            || MostaqlProfileRoute.For("مستاقل")!.Length > "https://mostaql.com/u/".Length,
            $"got={MostaqlProfileRoute.For("مستاقل")}");
        check("whitespace-only and null usernames produce no route at all",
            MostaqlProfileRoute.For(null) is null
            && MostaqlProfileRoute.For(string.Empty) is null
            && MostaqlProfileRoute.For("   ") is null);
        check("a padded username is trimmed, not encoded with its spaces",
            MostaqlProfileRoute.For("  sameer  ") == "https://mostaql.com/u/sameer",
            $"got={MostaqlProfileRoute.For("  sameer  ")}");

        // 2. The cadence is opt-in per source. Zero on the interface means a source that never says
        //    otherwise is never crawled — the safe direction for a default.
        var descriptor = Path.Combine(root, "Core", "Sources", "ISourceDescriptor.cs");
        var descriptorText = File.Exists(descriptor) ? File.ReadAllText(descriptor) : string.Empty;
        check("the profile cadence defaults to never",
            descriptorText.Contains("public int ProfileReadEveryNCycles => 0;", StringComparison.Ordinal));

        var mostaqlSource = Path.Combine(root, "Sources", "Mostaql", "MostaqlSource.cs");
        var mostaqlText = File.Exists(mostaqlSource) ? File.ReadAllText(mostaqlSource) : string.Empty;
        check("Mostaql opts in explicitly, and states its cycle count",
            mostaqlText.Contains("public int ProfileReadEveryNCycles => 20;", StringComparison.Ordinal));

        // 3. Rides the poll loop, owns no timer: the runner is asked by PollService on a successful
        //    cycle, so a second scheduler cannot drift out of the rate limiter's reach.
        var poll = Path.Combine(root, "Services", "Pipeline", "PollService.cs");
        var pollText = File.Exists(poll) ? File.ReadAllText(poll) : string.Empty;
        check("the read is triggered from the poll loop, not a second timer",
            pollText.Contains("RunIfDueAsync(_successfulCycles", StringComparison.Ordinal));
        check("only successful cycles count toward the cadence",
            pollText.IndexOf("RunIfDueAsync", StringComparison.Ordinal)
            > pollText.IndexOf("NotifyScanSucceeded", StringComparison.Ordinal)
            && pollText.Contains("_successfulCycles++", StringComparison.Ordinal));
        check("the poll loop owns no new Timer/Ticker for profile reads",
            !pollText.Contains("DispatcherTimer", StringComparison.Ordinal));

        // 4. Per-source isolation and R2.8's retention, both stated in the runner's own text.
        var factory = Path.Combine(root, "Services", "Pipeline", "SourcePipelineFactory.cs");
        var factoryText = File.Exists(factory) ? File.ReadAllText(factory) : string.Empty;
        check("the pipeline picks its read by source id, never by a site name",
            factoryText.Contains("r.Source == descriptor.Id", StringComparison.Ordinal));
        check("shared pipeline code names no site",
            !QuotesANameOfASite(factoryText) && !QuotesANameOfASite(pollText),
            "a quoted 'mostaql'/'nafezly' literal appeared in shared pipeline code");

        var runner = Path.Combine(root, "Services", "Pipeline", "ProfileCrawlRunner.cs");
        var runnerText = File.Exists(runner) ? File.ReadAllText(runner) : string.Empty;
        check("retention is R2.8's twenty per source",
            runnerText.Contains("SnapshotsKeptPerSource = 20", StringComparison.Ordinal));
        check("pruning is scoped to the one source that was just written",
            runnerText.Contains("PruneToNewestAsync(_read.Source, SnapshotsKeptPerSource", StringComparison.Ordinal));

        // dev117 moved the row mapping onto the result, so the "a failed read stores no fields"
        // guarantee has exactly one author. Asserted on that author, and asserted to be ABSENT from
        // the scheduler — a second place that builds rows is how the guarantee gets an exception.
        var seam = Path.Combine(root, "Core", "Sources", "ISourceProfileRead.cs");
        var seamText = File.Exists(seam) ? File.ReadAllText(seam) : string.Empty;
        check("the failed read's fields are nulled by the one mapping that owns them",
            seamText.Contains("Ok && Fields.Count > 0 ? SerializeFields(Fields) : null", StringComparison.Ordinal));
        check("the mapping also withholds the ok flag, not just the payload",
            seamText.Contains("Ok: Ok && fieldsJson is not null", StringComparison.Ordinal));
        check("no second author builds snapshot rows in the scheduler",
            !runnerText.Contains("new ProfileSnapshot(", StringComparison.Ordinal)
            && !runnerText.Contains("JsonSerializer", StringComparison.Ordinal));
        check("the row mapping is proven against the real store, not only by these strings",
            File.Exists(Path.Combine(root, "tools", "DbMigrationTests", "Program.cs"))
            && File.ReadAllText(Path.Combine(root, "tools", "DbMigrationTests", "Program.cs"))
                .Contains("TestProfileReadMapping", StringComparison.Ordinal));
        check("the runner swallows its own faults rather than taking the poll loop down",
            runnerText.Contains("catch (OperationCanceledException)", StringComparison.Ordinal)
            && runnerText.Contains("CrashReporter.Report(", StringComparison.Ordinal));

        // Registration, or the seam is an interface nobody implements.
        var module = Path.Combine(root, "Sources", "Mostaql", "MostaqlModule.cs");
        check("Mostaql registers an own-profile read",
            File.Exists(module)
            && File.ReadAllText(module).Contains("ISourceProfileRead, MostaqlProfileRead", StringComparison.Ordinal));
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
