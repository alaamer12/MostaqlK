using System.Text.RegularExpressions;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// v4 R2.4/R2.5/R2.6 and decision D62: اكتمال is a count over a module's own reference field set. These
/// gates are the proof that the rule lives in data rather than in a branch — the same discipline
/// <c>TestV4SchemaFieldSelfDescription</c> applies to the details renderer, applied to the profile page.
/// </summary>
internal static class V4Completeness
{
    private static readonly ISourceDescriptor[] Modules = [MostaqlSource.Instance, NafezlySource.Instance];

    /// <summary>Each module's canon is well-formed, and the engine over it behaves as the requirements say.</summary>
    public static void VerifyCanonIsFieldData(Action<string, bool, string?> report) // boundary: gate report callback strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);
        var scanned = 0;

        foreach (var descriptor in Modules)
        {
            var canon = descriptor.ProfileCanon;
            check($"{descriptor.Id} ships a reference profile for the ring", canon is not null);
            if (canon is null)
            {
                continue;
            }

            scanned++;

            // A repeated slug would count one fact twice and make the stored missing list ambiguous, so
            // uniqueness is checked before anything is measured.
            var keys = canon.Fields.Select(field => field.Key.ToString()).ToList();
            check($"{descriptor.Id} canon keys are unique",
                keys.Count == keys.Distinct(StringComparer.Ordinal).Count(),
                $"keys={string.Join(',', keys)}");

            var declared = 0;
            var read = 0;
            foreach (var field in canon.Fields)
            {
                check($"{descriptor.Id}.{field.Key} has an Arabic label",
                    !string.IsNullOrWhiteSpace(field.LabelAr.Value), field.LabelAr.Value);
                check($"{descriptor.Id}.{field.Key} has a display axis",
                    !string.IsNullOrWhiteSpace(field.AxisAr.Value), field.AxisAr.Value);

                // The key IS the vocabulary of both the stored missing list (R2.6) and tomorrow's
                // fields_json, so it stays a snake_case slug and never a display string.
                check($"{descriptor.Id}.{field.Key} is a canon slug",
                    Regex.IsMatch(field.Key.ToString(), "^[a-z][a-z0-9_]*$"), field.Key.ToString());

                if (field.Fill == ProfileCanonFill.UserEdits)
                {
                    declared++;

                    // A slot the user fills must judge itself; falling through to the scraped-key path
                    // would leave the form unable to ever raise the figure (R2.5).
                    check($"{descriptor.Id}.{field.Key} judges the form, not the crawl",
                        field.IsFilled is not null);
                }
                else
                {
                    read++;
                }
            }

            check($"{descriptor.Id} canon has both a form half and a read half",
                declared > 0 && read > 0, $"declared={declared} read={read}");

            // The engine over an empty profile and no read must report EVERY slot missing — R2.6's exact
            // list, with nothing dropped and nothing invented.
            var empty = new UserProfile { Source = descriptor.Id };
            var nothing = ProfileCompletenessEngine.Measure(canon, new ProfileFacts(empty, ProfileFacts.NoScrape));
            check($"{descriptor.Id}: an unread, unfilled profile is all gaps",
                nothing.Total.Value == canon.Total.Value && nothing.Filled.Value == 0 && nothing.Gaps.Count == canon.Total.Value,
                $"total={nothing.Total} filled={nothing.Filled} gaps={nothing.Gaps.Count}");

            // R2.5, proven as an inequality rather than asserted in prose: filling the form rows moves
            // the figure with no read at all.
            var typed = new UserProfile
            {
                Source = descriptor.Id,
                TargetBand = NonEmptyString.From(PlainString.From("25–50")),
                Availability = NonEmptyString.From(PlainString.From("نعم")),
                UsualSpeedDays = DurationDays.From(PlainInt.From(5)),
                Skills = [new ProfileTag(NonEmptyString.From(PlainString.From("python")), NonEmptyString.From(PlainString.From("Python")))],
            };
            var afterTyping = ProfileCompletenessEngine.Measure(canon, new ProfileFacts(typed, ProfileFacts.NoScrape));
            check($"{descriptor.Id}: filling the form raises اكتمال",
                afterTyping.Filled.Value > nothing.Filled.Value,
                $"{nothing.Filled} -> {afterTyping.Filled}");

            // A read slot is judged by the read: a fields_json carrying every read key leaves only the
            // form's own slots missing.
            var scraped = canon.Fields
                .Where(field => field.Fill != ProfileCanonFill.UserEdits)
                .ToDictionary(field => field.Key, _ => (PlainString?)PlainString.From("x"));
            var withRead = ProfileCompletenessEngine.Measure(canon, new ProfileFacts(empty, scraped));
            check($"{descriptor.Id}: a read fills exactly the read slots",
                withRead.Gaps.Count == canon.Fields.Count(field => field.Fill == ProfileCanonFill.UserEdits),
                $"gaps={string.Join(',', withRead.Gaps.Select(gap => gap.Key))}");
        }

        // Floor: both registered sources are scanned, so the gate cannot pass by finding nothing.
        check("both sources declare a canon", scanned >= 2, $"scanned={scanned}");
    }

    /// <summary>
    /// The per-source independence half of D62, measured rather than claimed: two sources with different
    /// reference sets score the SAME facts differently, and the shared engine holds no field list and no
    /// source name of its own.
    /// </summary>
    public static void VerifyDenominatorsArePerSource(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);
        var mostaql = MostaqlSource.Instance.ProfileCanon;
        var nafezly = NafezlySource.Instance.ProfileCanon;
        check("the two reference files differ in size by data alone",
            mostaql is not null && nafezly is not null && mostaql.Total != nafezly.Total,
            $"mostaql={mostaql?.Total} nafezly={nafezly?.Total}");
        if (mostaql is null || nafezly is null)
        {
            return;
        }

        var facts = new ProfileFacts(
            new UserProfile
            {
                Source = SourceId.Mostaql,
                TargetBand = NonEmptyString.From(PlainString.From("25–50")),
                Skills = [new ProfileTag(NonEmptyString.From(PlainString.From("python")), NonEmptyString.From(PlainString.From("Python")))],
            },
            new Dictionary<ProfileCanonKey, PlainString?>
            {
                [ProfileCanonKey.From(PlainString.From("rating"))] = PlainString.From("4.8"),
                [ProfileCanonKey.From(PlainString.From("bio"))] = PlainString.From("نبذة"),
            });

        var onMostaql = ProfileCompletenessEngine.Measure(mostaql, facts);
        var onNafezly = ProfileCompletenessEngine.Measure(nafezly, facts);

        // Same values, different denominators: the figures differ because the reference files differ,
        // and nothing anywhere compares the two numbers with each other.
        check("one fact set scores differently on each source's own reference",
            Math.Abs(onMostaql.Ratio.Value - onNafezly.Ratio.Value) > 0.001,
            $"{onMostaql.Ratio.Value:0.###} vs {onNafezly.Ratio.Value:0.###}");

        // «rating» is a Mostaql slot and not a Nafezly one: a read value must never be counted by a
        // source that does not list that field, and must never appear in its missing list either.
        var ratingKey = ProfileCanonKey.From(PlainString.From("rating"));
        check("a slot this site does not carry is neither counted nor demanded",
            !onNafezly.MissingKeys.Contains(ratingKey)
            && !onMostaql.MissingKeys.Contains(ratingKey),
            $"nafezly=[{string.Join(',', onNafezly.MissingKeys)}]");

        var engineText = File.ReadAllText(RepoPaths.CapabilitiesPath(
            root, "Core", "Analysis", "ProfileCompleteness", "ProfileCompletenessEngine.cs"));
        check("the completeness engine holds no field list and no source name",
            !engineText.Contains("\"mostaql\"", StringComparison.OrdinalIgnoreCase)
            && !engineText.Contains("\"nafezly\"", StringComparison.OrdinalIgnoreCase)
            && !engineText.Contains("SourceId.Mostaql", StringComparison.Ordinal)
            && !engineText.Contains("SourceId.Nafezly", StringComparison.Ordinal)
            && !engineText.Contains("SourceId.V3Nafezly", StringComparison.Ordinal));

        // The page reaches the ring through the descriptor, never through a source branch.
        var profileVm = File.ReadAllText(RepoPaths.MauiSharedPath(
            root, "Features", "Profile", "ViewModels", "ProfileEntryViewModel.cs"));
        check("the profile page reads the canon from the descriptor",
            profileVm.Contains("descriptor.ProfileCanon", StringComparison.Ordinal)
            && !profileVm.Contains("SourceId.Mostaql", StringComparison.Ordinal));
    }

    /// <summary>
    /// The scraped-field reader, because a completeness figure is only as honest as the values it trusts:
    /// a blank, an empty list and a non-object are all «not read», and a malformed row degrades to no
    /// facts instead of throwing on its way into a page.
    /// </summary>
    public static void VerifyScrapedFieldParsingIsStrict(Action<string, bool, string?> report) // boundary: gate report callback strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);
        check("a null read yields no facts",
            ProfileFacts.ParseScrapedFields(null).Count == 0);
        check("a malformed read yields no facts rather than throwing",
            ProfileFacts.ParseScrapedFields(PlainString.From("{not json")).Count == 0);
        check("a JSON array is not a field set",
            ProfileFacts.ParseScrapedFields(PlainString.From("[1,2]")).Count == 0);

        var facts = new ProfileFacts(
            new UserProfile { Source = SourceId.Mostaql },
            ProfileFacts.ParseScrapedFields(PlainString.From("""
                {"rating":"4.8","blank":"","empty_list":[],"list":["a"],"zero":0,"nothing":null,"yes":true}
                """)));

        check("a real value counts", facts.HasScraped(ProfileCanonKey.From(PlainString.From("rating"))).Value);
        check("a list with items counts", facts.HasScraped(ProfileCanonKey.From(PlainString.From("list"))).Value);
        check("a measured zero counts", facts.HasScraped(ProfileCanonKey.From(PlainString.From("zero"))).Value);
        check("an answered boolean counts", facts.HasScraped(ProfileCanonKey.From(PlainString.From("yes"))).Value);
        check("an empty string is not a value", !facts.HasScraped(ProfileCanonKey.From(PlainString.From("blank"))).Value);
        check("an empty list is not a value", !facts.HasScraped(ProfileCanonKey.From(PlainString.From("empty_list"))).Value);
        check("a null is not a value", !facts.HasScraped(ProfileCanonKey.From(PlainString.From("nothing"))).Value);
        check("an absent key is not a value", !facts.HasScraped(ProfileCanonKey.From(PlainString.From("never_written"))).Value);
    }

    /// <summary>
    /// The failure a first screenshot caught, made structural. A bindable property whose bound value
    /// equals its default never raises <c>propertyChanged</c> — so a control that only applies its state
    /// from those callbacks starts life unsized and invisible: the ring painted nothing and the disc
    /// printed no word, while every value was correct. The rule is therefore that the constructor paints
    /// the default state itself.
    /// </summary>
    public static void VerifyPortraitControlsApplyTheirDefaultState(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var cases = new (string Relative, string[] MustApply)[]
        {
            (RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "CompletenessRing", "CompletenessRing.cs"),
             ["ApplySize();"]),
            (RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "AvatarStage", "AvatarStage.cs"),
             ["ApplySize();", "ApplyFaceText();", "ApplyEdge();"]),
        };

        var scanned = 0;
        foreach (var (relative, applications) in cases)
        {
            var text = File.ReadAllText(relative);
            var className = Path.GetFileNameWithoutExtension(relative);

            // Anchored on the constructor's own signature, not on the first "public" in the file: the
            // first one is the class declaration, and the slice that follows it ends at the first field
            // initializer — which is how this gate reported a constructor that never was one.
            var ctorStart = text.IndexOf($"public {className}()", System.StringComparison.Ordinal);
            check($"{className}'s constructor is findable", ctorStart >= 0);
            if (ctorStart < 0)
            {
                continue;
            }

            var ctorEnd = text.IndexOf("\n    }", ctorStart, System.StringComparison.Ordinal);
            var ctor = text.Substring(ctorStart, ctorEnd - ctorStart);
            scanned++;

            foreach (var application in applications)
            {
                check($"{className} applies {application.TrimEnd(';')} in its constructor",
                    ctor.Contains(application, System.StringComparison.Ordinal));
            }
        }

        // Floor: both portrait controls are scanned, so the gate cannot pass by finding neither.
        check("both portrait controls are checked", scanned >= 2, $"scanned={scanned}");

        // And the unit is actually used on the Desktop XAML layout; Mobile now uses its single
        // canonical C# ProfilePage rather than a separate ProfileMobileLayout.xaml.
        var desktopLayout = File.ReadAllText(RepoPaths.TierPath(
            root, RepoPaths.DesktopRoot, "Features", "Profile", "Views", "Layouts", "ProfileWindowsLayout.xaml"));
        check("ProfileWindowsLayout composes the AvatarStage unit",
            desktopLayout.Contains("stage:AvatarStage", System.StringComparison.Ordinal));
        check("ProfileWindowsLayout does not hand-roll a second portrait",
            !desktopLayout.Contains("Source=\"{Binding AvatarPhoto", System.StringComparison.Ordinal));
    }

    /// <summary>
    /// The read-fact cards are the same canon data, so they inherit its two rules: a card is a slot the
    /// SITE filled (the typed facts already wear an editable cell, and one value shown twice is two
    /// chances to disagree), and its text is the read's own string, not something the page reformats.
    /// </summary>
    public static void VerifyShownFactsAreReadSlots(Action<string, bool, string?> report) // boundary: gate report callback strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var shown = 0;
        foreach (var descriptor in Modules)
        {
            var canon = descriptor.ProfileCanon;
            if (canon is null)
            {
                continue;
            }

            foreach (var field in canon.Fields.Where(field => field.ShownAsFact.Value))
            {
                shown++;
                check($"{descriptor.Id}.{field.Key} is a read slot, not a typed one",
                    field.Fill != ProfileCanonFill.UserEdits, field.Fill.ToString());
                check($"{descriptor.Id}.{field.Key} reads its own key for the card's text",
                    field.IsFilled is null);
            }

            var empty = new UserProfile { Source = descriptor.Id };

            // No read on file: no cards at all. The section is absent rather than a row of dashes, which
            // is what R6.9 means and what the app's IsVisible binds to.
            var unread = ProfileCompletenessEngine.Measure(canon, new ProfileFacts(empty, ProfileFacts.NoScrape));
            check($"{descriptor.Id} shows no fact card before any read",
                !unread.HasFacts.Value && unread.Facts.Count == 0);

            // A read that fills every shown slot produces exactly those cards, in the module's order,
            // carrying the site's text verbatim.
            var read = canon.Fields.Where(field => field.ShownAsFact.Value)
                .ToDictionary(field => field.Key, field => (PlainString?)PlainString.From("قيمة-" + field.Key));
            var measured = ProfileCompletenessEngine.Measure(
                canon, new ProfileFacts(empty, read));
            var expected = canon.Fields.Where(field => field.ShownAsFact.Value).Select(field => field.Key).ToList();
            check($"{descriptor.Id} shows exactly the slots it marked, in its own order",
                measured.Facts.Select(fact => fact.Key).SequenceEqual(expected),
                string.Join(',', measured.Facts.Select(fact => fact.Key)));
            check($"{descriptor.Id} prints the read's text, not a reformatted one",
                measured.Facts.All(fact => fact.Value.Value == read[fact.Key]?.Value));
            check($"{descriptor.Id}'s cards carry their display group",
                measured.Facts.All(fact => !string.IsNullOrWhiteSpace(fact.AxisAr.Value)));
        }

        // Floor: the six Mostaql cards plus Nafezly's are scanned, so the gate cannot pass on an empty list.
        check("the modules mark real fact slots", shown >= 6, $"shown={shown}");
    }

    /// <summary>
    /// The profile page reads its own disk and must not wait on a website to show what it found. A parity
    /// capture caught the opposite: the page awaited the session probe — a live HTTP request — before the
    /// try/finally that ends the loading state, so a slow site left the whole page on a shimmer. Ordering
    /// is the invariant, so the gate asserts the order in the file rather than trusting a comment.
    /// </summary>
    public static void VerifyProfileRenderDoesNotWaitOnNetwork(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var text = File.ReadAllText(RepoPaths.MauiSharedPath(
            root, "Features", "Profile", "ViewModels", "ProfileEntryViewModel.cs"));

        var renderEnds = text.IndexOf("IsLoading = false;", System.StringComparison.Ordinal);
        // The probe must stay OFF the render path entirely: a fire-and-forget call after the loading
        // state ends. An `await ProbeSessionAsync(` anywhere would put the network budget back in
        // front of the page, which is exactly the hostage this gate exists to prevent.
        var probeCall = text.IndexOf("_ = ProbeSessionAsync(", System.StringComparison.Ordinal);
        var awaitedProbe = text.IndexOf("await ProbeSessionAsync(", System.StringComparison.Ordinal);
        check("the page stops loading before it asks the site",
            renderEnds >= 0 && probeCall > renderEnds && awaitedProbe < 0,
            $"IsLoading=false@{renderEnds} probe@{probeCall} awaited@{awaitedProbe}");

        // And the ask is bounded: an unbounded await is the same hostage with a longer rope.
        check("the session probe runs inside a cancellation budget",
            text.Contains("new CancellationTokenSource(TimeSpan.FromSeconds(ProbeBudgetSeconds)", System.StringComparison.Ordinal)
            && text.Contains("probe.ProbeAsync(budget.Token", System.StringComparison.Ordinal));
        check("a probe that does not answer is Unknown, never Expired",
            text.Contains("catch (OperationCanceledException)", System.StringComparison.Ordinal)
            && text.Contains("state = SessionProbeState.Unknown;", System.StringComparison.Ordinal));

        // Nothing else in a view-model may await a probe: this is the only caller by design.
        var callers = RepoPaths.AllMauiClientRoots
            .Select(r => RepoPaths.TierPath(root, r, "Features"))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(file => File.ReadAllText(file).Contains("ProbeAsync(", System.StringComparison.Ordinal)
                && !file.EndsWith("ProfileEntryViewModel.cs", System.StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        check("only the profile page probes a session", callers.Count == 0, string.Join(',', callers));
    }
}
