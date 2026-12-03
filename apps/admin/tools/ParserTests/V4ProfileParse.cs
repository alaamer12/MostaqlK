using MostaqlK.Sources.Mostaql.Parsing;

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
    public static void Verify(Action<string, bool, string?> report, string root)
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var fixture = Path.Combine(root, "apps", "admin", "tools", "ParserTests", "Fixtures", "mostaql", "profile_u_scrubbed.html");
        check("the scrubbed /u/ fixture exists", File.Exists(path: fixture));
        if (!File.Exists(fixture))
        {
            return;
        }

        var html = File.ReadAllText(fixture);
        var fields = MostaqlProfileParser.Parse(html);

        // Identity block, values redacted in the fixture — the parser must still find the slots.
        check("name is read from h1.profile-name",
            fields.TryGetValue("name", out var name) && name == "[profile-name]", $"got={Fmt(name)}");
        check("bio is read from #about_content",
            fields.TryGetValue("bio", out var bio) && bio == "[bio-redacted]", $"got={Fmt(bio)}");
        check("title is read from li.profile-title",
            fields.ContainsKey("title"), $"got={Fmt(fields.GetValueOrDefault("title"))}");

        // The eight stats rows, by the Arabic label the page prints.
        var expectedRows = new[]
        {
            "rating", "completion_rate", "ontime_delivery_rate", "rehire_rate",
            "communication_success_rate", "avg_response_time_minutes", "registration_date", "last_seen",
        };
        foreach (var key in expectedRows)
        {
            check($"#user-stats row parsed into {key}",
                fields.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v),
                $"got={Fmt(v)} all=[{string.Join(",", fields.Select(kv => kv.Key + "=" + Fmt(kv.Value)))}]");
        }

        // The measurement that changed what these fields ARE: a band word, not a number.
        if (fields.TryGetValue("completion_rate", out var completion))
        {
            check("completion_rate carries the site's qualitative band, not a percentage",
                !completion!.Contains('%') && !completion.Any(char.IsDigit),
                $"value={Fmt(completion)}");
        }

        // Skills: eight chips became eight names, and the count is derivable from the same read.
        check("skills parsed from #user_skills chips",
            fields.TryGetValue("skills", out var skills) && skills!.Split(',').Length == 8,
            $"got={Fmt(skills)}");
        check("skills_count agrees with the chip list",
            fields.TryGetValue("skills_count", out var count) && count == "8", $"got={Fmt(count)}");

        // An unrated profile is five empty stars. That must land as a zero answer, not a gap.
        check("an unrated profile reads rating 0 rather than no answer",
            fields.TryGetValue("rating", out var rating) && rating == "0", $"got={Fmt(rating)}");

        // Absence must stay absence: keys the page does not carry are not invented.
        foreach (var absent in new[] { "total_completed_projects", "active_projects", "received_projects", "financial_deals", "target_band", "usual_speed_days", "availability", "category" })
        {
            check($"{absent} is not invented from a page that does not carry it",
                !fields.ContainsKey(absent));
        }

        check("the parser produced at least the eight stats keys plus identity",
            fields.Count >= 10, $"count={fields.Count}");

        // A redaction guard, re-run here so a future re-capture that leaks identity fails the gate
        // instead of the reader.
        check("the committed fixture holds no real avatar CDN and no real slug",
            !html.Contains("hsoubcdn", StringComparison.Ordinal) && !html.Contains("Abanoub", StringComparison.Ordinal));
    }

    private static string Fmt(string? value) => value is null ? "<absent>" : $"«{value}»";
}
