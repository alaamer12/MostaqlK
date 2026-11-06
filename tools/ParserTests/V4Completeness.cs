using System.Text.RegularExpressions;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;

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
    public static void VerifyCanonIsFieldData(Action<string, bool, string?> report)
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
            var keys = canon.Fields.Select(field => field.Key).ToList();
            check($"{descriptor.Id} canon keys are unique",
                keys.Count == keys.Distinct(StringComparer.Ordinal).Count(),
                $"keys={string.Join(',', keys)}");

            var declared = 0;
            var read = 0;
            foreach (var field in canon.Fields)
            {
                check($"{descriptor.Id}.{field.Key} has an Arabic label",
                    !string.IsNullOrWhiteSpace(field.LabelAr), field.LabelAr ?? "(null)");
                check($"{descriptor.Id}.{field.Key} has a display axis",
                    !string.IsNullOrWhiteSpace(field.AxisAr), field.AxisAr ?? "(null)");

                // The key IS the vocabulary of both the stored missing list (R2.6) and tomorrow's
                // fields_json, so it stays a snake_case slug and never a display string.
                check($"{descriptor.Id}.{field.Key} is a canon slug",
                    Regex.IsMatch(field.Key, "^[a-z][a-z0-9_]*$"), field.Key);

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
                nothing.Total == canon.Total && nothing.Filled == 0 && nothing.Gaps.Count == canon.Total,
                $"total={nothing.Total} filled={nothing.Filled} gaps={nothing.Gaps.Count}");

            // R2.5, proven as an inequality rather than asserted in prose: filling the form rows moves
            // the figure with no read at all.
            var typed = new UserProfile
            {
                Source = descriptor.Id,
                TargetBand = "25–50",
                Availability = "نعم",
                UsualSpeedDays = 5,
                Skills = [new ProfileTag("python", "Python")],
            };
            var afterTyping = ProfileCompletenessEngine.Measure(canon, new ProfileFacts(typed, ProfileFacts.NoScrape));
            check($"{descriptor.Id}: filling the form raises اكتمال",
                afterTyping.Filled > nothing.Filled,
                $"{nothing.Filled} -> {afterTyping.Filled}");

            // A read slot is judged by the read: a fields_json carrying every read key leaves only the
            // form's own slots missing.
            var scraped = canon.Fields
                .Where(field => field.Fill != ProfileCanonFill.UserEdits)
                .ToDictionary(field => field.Key, _ => (string?)"x", StringComparer.Ordinal);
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
    public static void VerifyDenominatorsArePerSource(Action<string, bool, string?> report, string root)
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
                TargetBand = "25–50",
                Skills = [new ProfileTag("python", "Python")],
            },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["rating"] = "4.8", ["bio"] = "نبذة" });

        var onMostaql = ProfileCompletenessEngine.Measure(mostaql, facts);
        var onNafezly = ProfileCompletenessEngine.Measure(nafezly, facts);

        // Same values, different denominators: the figures differ because the reference files differ,
        // and nothing anywhere compares the two numbers with each other.
        check("one fact set scores differently on each source's own reference",
            Math.Abs(onMostaql.Ratio - onNafezly.Ratio) > 0.001,
            $"{onMostaql.Ratio:0.###} vs {onNafezly.Ratio:0.###}");

        // «rating» is a Mostaql slot and not a Nafezly one: a read value must never be counted by a
        // source that does not list that field, and must never appear in its missing list either.
        check("a slot this site does not carry is neither counted nor demanded",
            !onNafezly.MissingKeys.Contains("rating", StringComparer.Ordinal)
            && !onMostaql.MissingKeys.Contains("rating", StringComparer.Ordinal),
            $"nafezly=[{string.Join(',', onNafezly.MissingKeys)}]");

        var engineText = File.ReadAllText(Path.Combine(
            root, "Core", "Analysis", "ProfileCompleteness", "ProfileCompletenessEngine.cs"));
        check("the completeness engine holds no field list and no source name",
            !engineText.Contains("\"mostaql\"", StringComparison.OrdinalIgnoreCase)
            && !engineText.Contains("\"nafezly\"", StringComparison.OrdinalIgnoreCase)
            && !engineText.Contains("SourceId.Mostaql", StringComparison.Ordinal)
            && !engineText.Contains("SourceId.Nafezly", StringComparison.Ordinal)
            && !engineText.Contains("SourceId.V3Nafezly", StringComparison.Ordinal));

        // The page reaches the ring through the descriptor, never through a source branch.
        var profileVm = File.ReadAllText(Path.Combine(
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
    public static void VerifyScrapedFieldParsingIsStrict(Action<string, bool, string?> report)
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);
        check("a null read yields no facts",
            ProfileFacts.ParseScrapedFields(null).Count == 0);
        check("a malformed read yields no facts rather than throwing",
            ProfileFacts.ParseScrapedFields("{not json").Count == 0);
        check("a JSON array is not a field set",
            ProfileFacts.ParseScrapedFields("[1,2]").Count == 0);

        var facts = new ProfileFacts(
            new UserProfile { Source = SourceId.Mostaql },
            ProfileFacts.ParseScrapedFields("""
                {"rating":"4.8","blank":"","empty_list":[],"list":["a"],"zero":0,"nothing":null,"yes":true}
                """));

        check("a real value counts", facts.HasScraped("rating"));
        check("a list with items counts", facts.HasScraped("list"));
        check("a measured zero counts", facts.HasScraped("zero"));
        check("an answered boolean counts", facts.HasScraped("yes"));
        check("an empty string is not a value", !facts.HasScraped("blank"));
        check("an empty list is not a value", !facts.HasScraped("empty_list"));
        check("a null is not a value", !facts.HasScraped("nothing"));
        check("an absent key is not a value", !facts.HasScraped("never_written"));
    }

    /// <summary>
    /// The failure a first screenshot caught, made structural. A bindable property whose bound value
    /// equals its default never raises <c>propertyChanged</c> — so a control that only applies its state
    /// from those callbacks starts life unsized and invisible: the ring painted nothing and the disc
    /// printed no word, while every value was correct. The rule is therefore that the constructor paints
    /// the default state itself.
    /// </summary>
    public static void VerifyPortraitControlsApplyTheirDefaultState(Action<string, bool, string?> report, string root)
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var cases = new (string Relative, string[] MustApply)[]
        {
            (System.IO.Path.Combine("UI", "PlatformComponents", "CompletenessRing", "CompletenessRing.cs"),
             ["ApplySize();"]),
            (System.IO.Path.Combine("UI", "PlatformComponents", "AvatarStage", "AvatarStage.cs"),
             ["ApplySize();", "ApplyFaceText();", "ApplyEdge();"]),
        };

        var scanned = 0;
        foreach (var (relative, applications) in cases)
        {
            var text = File.ReadAllText(Path.Combine(root, relative));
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

        // And the unit is actually used: a layout that re-rolls its own disc is a second implementation
        // of the thing it was meant to replace.
        foreach (var layout in new[] { "ProfileWindowsLayout", "ProfileMobileLayout" })
        {
            var xaml = File.ReadAllText(Path.Combine(
                root, "Features", "Profile", "Views", "Layouts", layout + ".xaml"));
            check($"{layout} composes the AvatarStage unit",
                xaml.Contains("stage:AvatarStage", System.StringComparison.Ordinal));
            check($"{layout} does not hand-roll a second portrait",
                !xaml.Contains("Source=\"{Binding AvatarPhoto", System.StringComparison.Ordinal));
        }
    }
}
