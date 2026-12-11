using MostaqlK.Sources.Mostaql.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// The Mostaql <c>/u/</c> profile parser, run against the scrubbed live capture (plan §11.4: fixtures
/// before claims). Every expectation here was read out of what the page actually serves on 2026-11-06 —
/// including the two things that contradict how the fields were written up: the four rate rows carry a
/// qualitative band word rather than a percentage, and an unrated profile renders five empty stars,
/// which is a real zero and not an absence.
/// </summary>
internal static class V4ProfileParse
{
    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var fixture = Path.Combine(root, "apps", "admin", "tools", "ParserTests", "Fixtures", "mostaql", "profile_u_scrubbed.html");
        check("the scrubbed /u/ fixture exists", File.Exists(path: fixture));
        if (!File.Exists(fixture))
        {
            return;
        }

        static ProfileCanonKey K(string key) => ProfileCanonKey.From(PlainString.From(key));

        var html = File.ReadAllText(fixture);
        var fields = MostaqlProfileParser.Parse(PlainString.From(html));

        // Identity block, values redacted in the fixture — the parser must still find the slots.
        check("name is read from h1.profile-name",
            fields.TryGetValue(K("name"), out var name) && name?.Value == "[profile-name]", $"got={Fmt(name)}");
        check("bio is read from #about_content",
            fields.TryGetValue(K("bio"), out var bio) && bio?.Value == "[bio-redacted]", $"got={Fmt(bio)}");
        check("title is read from li.profile-title",
            fields.ContainsKey(K("title")), $"got={Fmt(fields.GetValueOrDefault(K("title")))}");

        // The eight stats rows, by the Arabic label the page prints.
        var expectedRows = new[]
        {
            "rating", "completion_rate", "ontime_delivery_rate", "rehire_rate",
            "communication_success_rate", "avg_response_time_minutes", "registration_date", "last_seen",
        };
        foreach (var key in expectedRows)
        {
            check($"#user-stats row parsed into {key}",
                fields.TryGetValue(K(key), out var v) && !string.IsNullOrWhiteSpace(v?.Value),
                $"got={Fmt(v)} all=[{string.Join(",", fields.Select(kv => kv.Key.AsPlain().Value + "=" + Fmt(kv.Value)))}]");
        }

        // The measurement that changed what these fields ARE: a band word, not a number.
        if (fields.TryGetValue(K("completion_rate"), out var completion))
        {
            check("completion_rate carries the site's qualitative band, not a percentage",
                completion is not null && !completion.Value.Value.Contains('%') && !completion.Value.Value.Any(char.IsDigit),
                $"value={Fmt(completion)}");
        }

        // Skills: eight chips became eight names, and the count is derivable from the same read.
        check("skills parsed from #user_skills chips",
            fields.TryGetValue(K("skills"), out var skills) && skills is not null && skills.Value.Value.Split(',').Length == 8,
            $"got={Fmt(skills)}");
        check("skills_count agrees with the chip list",
            fields.TryGetValue(K("skills_count"), out var count) && count?.Value == "8", $"got={Fmt(count)}");

        // An unrated profile is five empty stars. That must land as a zero answer, not a gap.
        check("an unrated profile reads rating 0 rather than no answer",
            fields.TryGetValue(K("rating"), out var rating) && rating?.Value == "0", $"got={Fmt(rating)}");

        // Absence must stay absence: keys the page does not carry are not invented.
        foreach (var absent in new[] { "total_completed_projects", "active_projects", "received_projects", "financial_deals", "target_band", "usual_speed_days", "availability", "category" })
        {
            check($"{absent} is not invented from a page that does not carry it",
                !fields.ContainsKey(K(absent)));
        }

        check("the parser produced at least the eight stats keys plus identity",
            fields.Count >= 10, $"count={fields.Count}");

        // A redaction guard, re-run here so a future re-capture that leaks identity fails the gate
        // instead of the reader.
        check("the committed fixture holds no real avatar CDN and no real slug",
            !html.Contains("hsoubcdn", StringComparison.Ordinal) && !html.Contains("Abanoub", StringComparison.Ordinal));
    }

    private static string Fmt(PlainString? value) => value is null ? "<absent>" : $"«{value.Value.Value}»";
}
