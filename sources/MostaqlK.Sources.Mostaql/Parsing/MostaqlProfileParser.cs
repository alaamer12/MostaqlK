using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Parsing;

/// <summary>
/// Reads the fields a Mostaql <c>/u/{username}</c> page actually carries into the derived shape the
/// profile projection consumes (R1.6: scraped and manual answers are the same shape, so the canon can
/// judge either without knowing where a value came from).
/// <para>
/// The key set is <b>measured, not aspired to</b>. Run against a live page on 2026-11-06 (fixture
/// <c>profile_u_scrubbed.html</c>, captured behind the WAF token), the page yields the eight
/// <c>#user-stats</c> rows, the name, the title, the bio, the skill chips, the star rating, the review
/// count, the portfolio block and the verifications block — and nothing else. So this parser asks for
/// exactly those, and a key it cannot find stays absent from the result rather than being guessed at:
/// absence is what makes the completeness gap honest. The four rate rows carry a qualitative band word
/// inside <c>label.label-rating-*</c>, <b>not a percentage</b>, which is the discovery that keeps D62's
/// count semantics from quietly becoming a claim about numbers the site never publishes.
/// </para>
/// <para>
/// Module-side, because every string here is one site's DOM and Arabic vocabulary (the repo's rule is
/// that shared code stays source-blind). Pure: HTML in, fields out, no network, no repository — so the
/// fixture can drive it from the offline harness.
/// </para>
/// </summary>
public static class MostaqlProfileParser
{
    private static ProfileCanonKey K(string value) => ProfileCanonKey.From(PlainString.From(value));

    /// <summary>
    /// <c>#user-stats</c> row label → canon key. Matched by containment because the cell wraps the
    /// label in a tooltip <c>&lt;span title="…"&gt;</c> whose text arrives concatenated.
    /// </summary>
    private static readonly (string Label, ProfileCanonKey Key)[] StatRows =
    [
        ("التقييمات", K("rating")),
        ("إكمال المشاريع", K("completion_rate")),
        ("التسليم بالموعد", K("ontime_delivery_rate")),
        ("إعادة التوظيف", K("rehire_rate")),
        ("نجاح التواصلات", K("communication_success_rate")),
        ("متوسط سرعة الرد", K("avg_response_time_minutes")),
        ("تاريخ التسجيل", K("registration_date")),
        ("آخر تواجد", K("last_seen")),
    ];

    private static readonly Regex Digits = new(@"\d[\d,.]*", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Returns every field the page answers, keyed by canon key. Never throws for a missing
    /// field — a page that does not carry it is a correct page with a gap.</summary>
    public static Dictionary<ProfileCanonKey, PlainString?> Parse(PlainString html)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw ParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(MostaqlProfileParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var fields = new Dictionary<ProfileCanonKey, PlainString?>();

        Put(fields, K("name"), FirstText(doc, "//h1[contains(concat(' ', normalize-space(@class), ' '), ' profile-name ')]", "//h1//bdi", "//h1"));
        Put(fields, K("title"), FirstText(doc, "//li[contains(concat(' ', normalize-space(@class), ' '), ' profile-title ')]//a", "//li[contains(concat(' ', normalize-space(@class), ' '), ' profile-title ')]", "//p[contains(concat(' ', normalize-space(@class), ' '), ' freelancer-title ')]"));
        Put(fields, K("bio"), FirstText(doc, "//*[@id='about_content']"));
        Put(fields, K("location"), FirstText(doc, "//li[contains(concat(' ', normalize-space(@class), ' '), ' profile-country ')]", "//*[contains(concat(' ', normalize-space(@class), ' '), ' usercard__country ')]"));

        var skills = SkillNames(doc);
        if (skills.Count > 0)
        {
            // A list flattened into the one string shape the derived record allows; the profile page
            // re-splits it for display. Comma because the mockup renders chips, not a sentence.
            fields[K("skills")] = PlainString.From(string.Join(", ", skills));
            fields[K("skills_count")] = PlainString.From(skills.Count.ToString(CultureInfo.InvariantCulture));
        }

        Put(fields, K("rating"), RatingText(doc));
        Put(fields, K("reviews_count"), CountNear(doc, "//a[contains(@href, '#reviews')]", "//*[contains(concat(' ', normalize-space(@class), ' '), ' reviews-count ')]"));
        Put(fields, K("portfolio_count"), PortfolioCount(doc));
        Put(fields, K("verifications"), VerificationNames(doc));

        foreach (var (label, key) in StatRows)
        {
            var value = StatValue(doc, label);
            if (value is not null)
            {
                fields[key] = PlainString.From(value);
            }
        }

        return fields;
    }

    private static void Put(IDictionary<ProfileCanonKey, PlainString?> fields, ProfileCanonKey key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            fields[key] = PlainString.From(value);
        }
    }

    private static string? FirstText(HtmlDocument doc, params string[] xPaths)
    {
        foreach (var path in xPaths)
        {
            var node = doc.DocumentNode.SelectSingleNode(path);
            var text = node is null ? null : HtmlEntity.DeEntitize(node.InnerText).Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return Normalize(text);
            }
        }

        return null;
    }

    /// <summary>
    /// The value cell of one stats row. The row is <c>&lt;tr&gt;&lt;td&gt;label&lt;/td&gt;&lt;td&gt;value&lt;/td&gt;&lt;/tr&gt;</c>;
    /// the label cell also carries a tooltip title, hence the contains-match on the row rather than on a
    /// dedicated id.
    /// </summary>
    private static string? StatValue(HtmlDocument doc, string label)
    {
        var rows = doc.DocumentNode.SelectNodes("//*[@id='user-stats']//tr");
        if (rows is null)
        {
            return null;
        }

        foreach (var row in rows)
        {
            var cells = row.SelectNodes("./td");
            if (cells is null || cells.Count < 2)
            {
                continue;
            }

            var rowLabel = HtmlEntity.DeEntitize(cells[0].InnerText);
            if (!rowLabel.Contains(label, StringComparison.Ordinal))
            {
                continue;
            }

            // A star row is not text: the figure is how many of the five stars are filled.
            var stars = cells[1].SelectNodes(".//i[contains(concat(' ', normalize-space(@class), ' '), ' fa-star ')]");
            if (stars is { Count: > 0 })
            {
                return stars.Count.ToString(CultureInfo.InvariantCulture);
            }

            var text = HtmlEntity.DeEntitize(cells[1].InnerText).Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            // The rating row prints its figure wrapped in parentheses — «(0)» — which is a count
            // display, not part of the value. A bare wrapped figure is unwrapped so the answer is the
            // number itself; text with words in it is left alone.
            text = Normalize(text);
            if (text.Length > 2 && (text.StartsWith('(') || text.StartsWith('（')) && (text.EndsWith(')') || text.EndsWith('）')))
            {
                text = text[1..^1].Trim();
            }

            return text.Length == 0 ? null : text;
        }

        return null;
    }

    private static string? RatingText(HtmlDocument doc)
    {
        var filled = doc.DocumentNode.SelectNodes("//span[contains(concat(' ', normalize-space(@class), ' '), ' rating ')]//i[contains(concat(' ', normalize-space(@class), ' '), ' fa-star ')]");
        if (filled is { Count: > 0 })
        {
            return filled.Count.ToString(CultureInfo.InvariantCulture);
        }

        // Five fa-star-o with no filled star is a real answer: rated, zero. It is kept as "0" rather
        // than dropped, because an unanswered slot and an answered-but-zero slot must not agree.
        var empty = doc.DocumentNode.SelectNodes("//span[contains(concat(' ', normalize-space(@class), ' '), ' rating ')]//i[contains(concat(' ', normalize-space(@class), ' '), ' fa-star-o ')]");
        return empty is { Count: > 0 } ? "0" : null;
    }

    private static List<string> SkillNames(HtmlDocument doc)
    {
        var nodes = doc.DocumentNode.SelectNodes("//*[@id='user_skills']//li[contains(concat(' ', normalize-space(@class), ' '), ' skills__item ')]")
            ?? doc.DocumentNode.SelectNodes("//ul[contains(concat(' ', normalize-space(@class), ' '), ' skills ')]//li");
        return TextList(nodes);
    }

    private static string? VerificationNames(HtmlDocument doc)
    {
        // The block is #profile-stats, whose own heading is «توثيقات». Verified items are marked with
        // the success check icon; the names, when present, are the row text around it.
        var block = doc.DocumentNode.SelectSingleNode("//*[@id='profile-stats']");
        if (block is null)
        {
            return null;
        }

        var checks = block.SelectNodes(".//i[contains(concat(' ', normalize-space(@class), ' '), ' fa-check ')]")
            ?? doc.DocumentNode.SelectNodes("//i[contains(concat(' ', normalize-space(@class), ' '), ' fa-check ')][contains(concat(' ', normalize-space(@class), ' '), ' text-success ')]");
        if (checks is null || checks.Count == 0)
        {
            return "0";
        }

        return checks.Count.ToString(CultureInfo.InvariantCulture);
    }

    private static string? PortfolioCount(HtmlDocument doc)
    {
        var items = doc.DocumentNode.SelectNodes("//*[@id='portfolio']//li") ?? doc.DocumentNode.SelectNodes("//*[@id='portfolio']//*[contains(concat(' ', normalize-space(@class), ' '), ' portfolio-item ')]");
        return items?.Count.ToString(CultureInfo.InvariantCulture);
    }

    private static string? CountNear(HtmlDocument doc, params string[] xPaths)
    {
        foreach (var path in xPaths)
        {
            var node = doc.DocumentNode.SelectSingleNode(path);
            if (node is null)
            {
                continue;
            }

            var match = Digits.Match(HtmlEntity.DeEntitize(node.InnerText));
            if (match.Success)
            {
                return match.Value.Replace(",", string.Empty).Replace(".", string.Empty, false, CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static List<string> TextList(HtmlNodeCollection? nodes)
    {
        var names = new List<string>();
        if (nodes is null)
        {
            return names;
        }

        foreach (var node in nodes)
        {
            var text = Normalize(HtmlEntity.DeEntitize(node.InnerText).Trim());
            if (!string.IsNullOrEmpty(text) && !names.Contains(text, StringComparer.Ordinal))
            {
                names.Add(text);
            }
        }

        return names;
    }

    /// <summary>The cells arrive with the label's tooltip markup folded into the text, so runs of
    /// whitespace and the RTL isolate marks are flattened here rather than at every consumer.</summary>
    private static string Normalize(string text)
        => Regex.Replace(text, @"[\u200e\u200f\u202a-\u202e\s]+", " ", RegexOptions.None, TimeSpan.FromSeconds(1)).Trim();
}
