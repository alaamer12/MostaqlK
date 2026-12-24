using System.Text;

using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin alert card renderer (Ring 1, /display + /fc + /bugfree discipline):
/// produces Telegram HTML ≤ 4096 UTF-16 units with balanced tags, BiDi-isolated
/// mixed-direction fields, per-field capability degradation (Unavailable → omit,
/// never "0"/"—"; Full-but-absent → "—" placeholder), source-native currency placement,
/// and a progressive truncation ladder that always lands on valid HTML.
/// </summary>
public static class TelegramMessageFormatter
{
    /// <summary>Telegram's hard cap: 4096 UTF-16 code units per message.</summary>
    public const int MaxUtf16Units = 4096;

    private const string Placeholder = "—";

    /// <summary>
    /// Renders one project card. <paramref name="fieldSupport"/> maps
    /// <see cref="TelegramProjectField"/> keys to their /fc level for this project's
    /// source; missing keys default to <see cref="FieldSupport.Full"/>.
    /// </summary>
    public static string Format(
        CachedProject project,
        TelegramMessageProfile profile,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        IReadOnlyDictionary<TelegramProjectField, FieldSupport>? fieldSupport = null,
        string? sourceDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(copy);

        fieldSupport ??= new Dictionary<TelegramProjectField, FieldSupport>();
        FieldSupport Support(TelegramProjectField key) =>
            fieldSupport.TryGetValue(key, out var level) ? level : FieldSupport.Full;

        // Progressive ladder: full card → shorter excerpt → compact → hard truncate.
        foreach (var (attemptProfile, sentences, units) in new (TelegramMessageProfile Profile, int Sentences, int Units)[]
        {
            (profile, 2, MaxUtf16Units),
            (profile, 1, MaxUtf16Units),
            (TelegramMessageProfile.CompactAlert, 1, MaxUtf16Units),
        })
        {
            var rendered = RenderOnce(project, attemptProfile, sentences, copy, languageTag,
                Support, sourceDisplayName, units);
            if (rendered.Length <= MaxUtf16Units && IsBalancedHtml(rendered))
            {
                return rendered;
            }
        }

        // Last resort: strip to title + link only — always fits, always balanced.
        return RenderCompactFloor(project, copy, languageTag);
    }

    private static string RenderOnce(
        CachedProject project,
        TelegramMessageProfile profile,
        int maxSentences,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        Func<TelegramProjectField, FieldSupport> support,
        string? sourceDisplayName,
        int charBudget)
    {
        var sb = new StringBuilder(charBudget);
        sb.Append("<b>").Append(TelegramHtmlEscaper.Isolate(project.Title)).Append("</b>\n");

        if (profile != TelegramMessageProfile.DigestItem)
        {
            sb.Append(TelegramHtmlEscaper.Isolate(copy.NewProjectAlert(languageTag))).Append('\n');
        }

        var meta = new List<string>();
        if (!string.IsNullOrEmpty(sourceDisplayName))
        {
            meta.Add($"{TelegramHtmlEscaper.Escape(copy.LabelSource(languageTag))}: {TelegramHtmlEscaper.Isolate(sourceDisplayName)}");
        }

        var budget = RenderBudget(project, support(TelegramProjectField.Budget));
        if (budget is not null)
        {
            meta.Add($"{TelegramHtmlEscaper.Escape(copy.LabelBudget(languageTag))}: {budget}");
        }

        var proposals = RenderCount(project.ProposalCount, null,
            support(TelegramProjectField.ProposalCount));
        if (proposals is not null)
        {
            meta.Add($"{TelegramHtmlEscaper.Escape(copy.LabelProposals(languageTag))}: {proposals}");
        }

        var duration = RenderText(project.DurationText, support(TelegramProjectField.Duration));
        if (duration is not null)
        {
            meta.Add($"{TelegramHtmlEscaper.Escape(copy.LabelDuration(languageTag))}: {duration}");
        }

        var skills = RenderSkills(project, support(TelegramProjectField.Skills));
        if (skills is not null)
        {
            meta.Add($"{TelegramHtmlEscaper.Escape(copy.LabelSkills(languageTag))}: {skills}");
        }

        var owner = RenderText(project.OwnerRating, support(TelegramProjectField.OwnerRating));
        if (owner is not null)
        {
            meta.Add(owner);
        }

        if (meta.Count > 0)
        {
            sb.Append(string.Join(" · ", meta)).Append('\n');
        }

        if (profile != TelegramMessageProfile.CompactAlert)
        {
            var excerpt = SentenceExcerptExtractor.Extract(project.Description, maxSentences);
            if (excerpt.Length > 0)
            {
                sb.Append(TelegramHtmlEscaper.Isolate(excerpt)).Append('\n');
            }
        }

        sb.Append("<a href=\"").Append(TelegramHtmlEscaper.Escape(project.Url.ToString())).Append("\">")
            .Append(TelegramHtmlEscaper.Escape(copy.OpenProject(languageTag))).Append("</a>");
        return sb.ToString();
    }

    private static string RenderCompactFloor(CachedProject project, ITelegramCopyPack copy, LanguageTag languageTag)
    {
        var escapedTitle = TelegramHtmlEscaper.Escape(Utf16Text.Sanitize(project.Title));
        var link = "<a href=\"" + TelegramHtmlEscaper.Escape(project.Url.ToString()) + "\">"
            + TelegramHtmlEscaper.Escape(copy.OpenProject(languageTag)) + "</a>";

        // "<b>" + FSI + title + PDI + "</b>\n" + link — the title is the only variable
        // part, so it gets exactly the remaining budget. Never truncate the composed
        // HTML: a mid-tag cut produces unbalanced markup Telegram rejects (TG-004 loop).
        var titleBudget = MaxUtf16Units - (3 + 2 + 5 + link.Length);
        if (titleBudget > 0)
        {
            var title = TruncateEscapedField(escapedTitle, titleBudget);
            return $"<b>{TelegramHtmlEscaper.Fsi}{title}{TelegramHtmlEscaper.Pdi}</b>\n{link}";
        }

        if (link.Length <= MaxUtf16Units)
        {
            return link;
        }

        // Pathological URL leaves no room for an anchor: bold title + bare URL text.
        const int fixedOverhead = 3 + 2 + 5; // <b> + FSI + PDI + </b>\n
        var urlBudget = Math.Max(1, (MaxUtf16Units - fixedOverhead) / 2);
        var shownUrl = TruncateEscapedField(TelegramHtmlEscaper.Escape(project.Url.ToString()), urlBudget);
        var spareTitle = MaxUtf16Units - fixedOverhead - shownUrl.Length - 1;
        var shownTitle = spareTitle > 0
            ? TruncateEscapedField(escapedTitle, spareTitle)
            : string.Empty;
        return $"<b>{TelegramHtmlEscaper.Fsi}{shownTitle}{TelegramHtmlEscaper.Pdi}</b>\n{shownUrl}";
    }

    /// <summary>
    /// Cuts an already-escaped field at <paramref name="maxUnits"/> UTF-16 units without
    /// splitting a surrogate pair or leaving a dangling <c>&amp;</c>/<c>&lt;</c>/<c>&gt;</c>
    /// entity — both produce invalid Telegram HTML.
    /// </summary>
    private static string TruncateEscapedField(string escaped, int maxUnits)
    {
        if (escaped.Length <= maxUnits)
        {
            return escaped;
        }

        var cut = maxUnits;
        if (char.IsHighSurrogate(escaped[cut - 1]))
        {
            cut--;
        }

        var amp = escaped.LastIndexOf('&', cut - 1, cut);
        if (amp >= 0 && escaped.IndexOf(';', amp, cut - amp) < 0)
        {
            cut = amp;
        }

        return escaped[..cut];
    }

    /// <summary>/fc budget line: Unavailable → null (omit); Full+absent → "—"; else value.</summary>
    private static string? RenderBudget(CachedProject project, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        var amount = project.BudgetText;
        if (string.IsNullOrWhiteSpace(amount) && project.BudgetMin is not null)
        {
            amount = project.BudgetMax is not null
                ? $"{project.BudgetMin} - {project.BudgetMax} {project.CurrencyIso ?? string.Empty}".Trim()
                : $"{project.BudgetMin} {project.CurrencyIso ?? string.Empty}".Trim();
        }

        if (string.IsNullOrWhiteSpace(amount))
        {
            return support == FieldSupport.Full ? Placeholder : null;
        }

        var rendered = TelegramHtmlEscaper.Isolate(amount);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderCount(
        long? count, string? countText, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        if (count is null && string.IsNullOrWhiteSpace(countText))
        {
            return support == FieldSupport.Full ? Placeholder : null;
        }

        var value = count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? countText!;
        var rendered = TelegramHtmlEscaper.Isolate(value);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderText(string? value, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var rendered = TelegramHtmlEscaper.Isolate(value);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderSkills(CachedProject project, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable || project.Skills.Count == 0)
        {
            return null;
        }

        var joined = string.Join(", ", project.Skills.Take(5));
        var rendered = TelegramHtmlEscaper.Isolate(joined);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    /// <summary>Verifies tag depth never goes negative and returns to zero — defensive gate.</summary>
    private static bool IsBalancedHtml(string html)
    {
        var depth = 0;
        var i = 0;
        while (i < html.Length)
        {
            var next = html.IndexOf('<', i);
            if (next < 0)
            {
                break;
            }

            var rest = html.AsSpan(next);
            if (rest.StartsWith("</b>") || rest.StartsWith("</a>"))
            {
                if (--depth < 0)
                {
                    return false;
                }

                i = next + 4;
            }
            else if (rest.StartsWith("<b>") || rest.StartsWith("<a "))
            {
                depth++;
                var end = html.IndexOf('>', next);
                i = end < 0 ? html.Length : end + 1;
            }
            else
            {
                i = next + 1;
            }
        }

        return depth == 0;
    }
}
