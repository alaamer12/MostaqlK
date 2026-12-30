using System.Globalization;
using System.Text;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Formatting;
using MostaqlK.Telegram.Localization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin alert card renderer (Ring 1, /display + /fc + /bugfree discipline):
/// produces Telegram HTML ≤ 4096 UTF-16 units with balanced tags, BiDi-isolated
/// mixed-direction fields, per-field capability degradation (Unavailable → omit,
/// never "0"/"—"; Full-but-absent → <see cref="Placeholder.Unknown"/>), source-native
/// currency placement via <see cref="BudgetFormatter"/>, honest Medallion v16 shape labels,
/// and a progressive truncation ladder that always lands on valid HTML.
/// </summary>
public static class TelegramMessageFormatter
{
    /// <summary>Telegram's hard cap: 4096 UTF-16 code units per message.</summary>
    public const int MaxUtf16Units = 4096;

    private static readonly PositiveInt TwoSentences = PositiveInt.From(PlainInt.From(2));
    private static readonly PositiveInt OneSentence = PositiveInt.From(PlainInt.From(1));

    /// <summary>
    /// Renders one project card. <paramref name="fieldSupport"/> maps
    /// <see cref="TelegramProjectField"/> keys to their /fc level for this project's
    /// source; missing keys default to <see cref="FieldSupport.Full"/>.
    /// </summary>
    public static NonEmptyString Format(
        CachedProject project,
        TelegramMessageProfile profile,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        IReadOnlyDictionary<TelegramProjectField, FieldSupport>? fieldSupport = null,
        PlainString? sourceDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(copy);

        fieldSupport ??= new Dictionary<TelegramProjectField, FieldSupport>();
        FieldSupport Support(TelegramProjectField key) =>
            fieldSupport.TryGetValue(key, out var level) ? level : FieldSupport.Full;

        var effectiveSourceName = sourceDisplayName is { } explicitName && !string.IsNullOrWhiteSpace(explicitName.Value)
            ? explicitName.Value
            : project.SourceDisplayName?.Value;

        // Progressive ladder: full card → shorter excerpt → compact → hard truncate.
        foreach (var (attemptProfile, sentences) in new (TelegramMessageProfile Profile, PositiveInt Sentences)[]
        {
            (profile, TwoSentences),
            (profile, OneSentence),
            (TelegramMessageProfile.CompactAlert, OneSentence),
        })
        {
            var rendered = RenderOnce(project, attemptProfile, sentences, copy, languageTag,
                Support, effectiveSourceName, MaxUtf16Units);
            if (rendered.Length <= MaxUtf16Units && IsBalancedHtml(rendered))
            {
                return NonEmptyString.From(PlainString.From(rendered));
            }
        }

        // Last resort: strip to title + link only — always fits, always balanced.
        return NonEmptyString.From(PlainString.From(RenderCompactFloor(project, copy, languageTag)));
    }

    private static string Esc(string? value) =>
        TelegramHtmlEscaper.Escape(PlainString.From(value)).Value;

    private static string Iso(string? value) =>
        TelegramHtmlEscaper.Isolate(PlainString.From(value)).Value;

    private static string RenderOnce(
        CachedProject project,
        TelegramMessageProfile profile,
        PositiveInt maxSentences,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        Func<TelegramProjectField, FieldSupport> support,
        string? sourceDisplayName,
        int charBudget)
    {
        var sb = new StringBuilder(charBudget);
        sb.Append("<b>").Append(Iso(project.Title.Primitive.Value)).Append("</b>\n");

        if (profile != TelegramMessageProfile.DigestItem)
        {
            sb.Append(Iso(copy.NewProjectAlert(languageTag))).Append('\n');
        }

        var meta = new List<string>();
        if (!string.IsNullOrEmpty(sourceDisplayName))
        {
            meta.Add($"{Esc(copy.LabelSource(languageTag))}: {Iso(sourceDisplayName)}");
        }

        var budget = RenderBudget(project, copy, languageTag, support(TelegramProjectField.Budget));
        if (budget is not null)
        {
            meta.Add($"{Esc(copy.LabelBudget(languageTag))}: {budget}");
        }

        var proposals = RenderCount(
            project.ProposalCount?.Primitive.Value,
            project.ProposalCountText?.Value,
            support(TelegramProjectField.ProposalCount));
        if (proposals is not null)
        {
            meta.Add($"{Esc(copy.LabelProposals(languageTag))}: {proposals}");
        }

        var duration = RenderDuration(project, copy, languageTag, support(TelegramProjectField.Duration));
        if (duration is not null)
        {
            meta.Add($"{Esc(copy.LabelDuration(languageTag))}: {duration}");
        }

        var skills = RenderSkills(project, support(TelegramProjectField.Skills));
        if (skills is not null)
        {
            meta.Add($"{Esc(copy.LabelSkills(languageTag))}: {skills}");
        }

        var client = RenderClient(project, copy, languageTag, support(TelegramProjectField.OwnerRating));
        if (client is not null)
        {
            meta.Add(client);
        }

        if (meta.Count > 0)
        {
            sb.Append(string.Join(" · ", meta)).Append('\n');
        }

        if (profile != TelegramMessageProfile.CompactAlert)
        {
            var excerpt = SentenceExcerptExtractor.Extract(project.Description, maxSentences).Value;
            if (excerpt.Length > 0)
            {
                sb.Append(Iso(excerpt)).Append('\n');
            }
        }

        sb.Append("<a href=\"").Append(Esc(project.Url.ToString())).Append("\">")
            .Append(Esc(copy.OpenProject(languageTag))).Append("</a>");
        return sb.ToString();
    }

    private static string RenderCompactFloor(CachedProject project, ITelegramCopyPack copy, LanguageTag languageTag)
    {
        var escapedTitle = Esc(Utf16Text.Sanitize(project.Title.Primitive.AsPlain())?.Value);
        var link = "<a href=\"" + Esc(project.Url.ToString()) + "\">"
            + Esc(copy.OpenProject(languageTag)) + "</a>";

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

        const int fixedOverhead = 3 + 2 + 5; // <b> + FSI + PDI + </b>\n
        var urlBudget = Math.Max(1, (MaxUtf16Units - fixedOverhead) / 2);
        var shownUrl = TruncateEscapedField(Esc(project.Url.ToString()), urlBudget);
        var spareTitle = MaxUtf16Units - fixedOverhead - shownUrl.Length - 1;
        var shownTitle = spareTitle > 0
            ? TruncateEscapedField(escapedTitle, spareTitle)
            : string.Empty;
        return $"<b>{TelegramHtmlEscaper.Fsi}{shownTitle}{TelegramHtmlEscaper.Pdi}</b>\n{shownUrl}";
    }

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

    /// <summary>
    /// /fc + ADR-0023 budget line: Unavailable → null (omit); Unset/Qualitative → honest label;
    /// numeric bounds formatted through shared <see cref="BudgetFormatter.Format"/> honoring
    /// <see cref="CurrencyPlacement"/> (Prefix vs Suffix); handles BudgetMax-only ranges too.
    /// </summary>
    private static string? RenderBudget(
        CachedProject project,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        string? amount = null;

        if (project.BudgetShape == BudgetShapeKind.Unset)
        {
            amount = copy.BudgetUnset(languageTag);
        }
        else if (project.BudgetShape == BudgetShapeKind.Qualitative)
        {
            amount = !string.IsNullOrWhiteSpace(project.BudgetText?.Value)
                ? project.BudgetText!.Value.Value
                : copy.BudgetQualitative(languageTag);
        }
        else
        {
            var currency = project.CurrencyIso is { } iso ? iso.AsPlain() : PlainString.Empty;
            var rawRange = ComposeRawBudgetRange(project);
            if (!string.IsNullOrWhiteSpace(rawRange))
            {
                amount = BudgetFormatter.Format(
                    PlainString.From(rawRange),
                    currency,
                    project.CurrencyPlacement).Value;
            }
            else if (!string.IsNullOrWhiteSpace(project.BudgetText?.Value))
            {
                amount = BudgetFormatter.Format(
                    project.BudgetText,
                    currency,
                    project.CurrencyPlacement).Value;
            }
        }

        if (string.IsNullOrWhiteSpace(amount))
        {
            return support == FieldSupport.Full ? Placeholder.Unknown : null;
        }

        var rendered = Iso(amount);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? ComposeRawBudgetRange(CachedProject project)
    {
        var min = project.BudgetMin?.Value;
        var max = project.BudgetMax?.Value;
        if (!string.IsNullOrWhiteSpace(min) && !string.IsNullOrWhiteSpace(max))
        {
            return min == max ? min : $"{min} - {max}";
        }

        if (!string.IsNullOrWhiteSpace(min))
        {
            return min;
        }

        if (!string.IsNullOrWhiteSpace(max))
        {
            return max;
        }

        return null;
    }

    private static string? RenderDuration(
        CachedProject project,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        string? value = project.DurationShape switch
        {
            DurationShapeKind.Unset => copy.DurationUnset(languageTag),
            DurationShapeKind.Bucket when string.IsNullOrWhiteSpace(project.DurationText?.Value) =>
                copy.DurationBucket(languageTag),
            _ => project.DurationText?.Value,
        };

        if (string.IsNullOrWhiteSpace(value))
        {
            return support == FieldSupport.Full ? null : null;
        }

        var rendered = Iso(value);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderClient(
        CachedProject project,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        var label = project.ClientIdentityState switch
        {
            ClientIdentityState.Anonymous => $"{Esc(copy.LabelClient(languageTag))}: {Iso(copy.ClientAnonymous(languageTag))}",
            ClientIdentityState.AuthGated => $"{Esc(copy.LabelClient(languageTag))}: {Iso(copy.ClientAuthGated(languageTag))}",
            _ => null,
        };

        var rating = RenderText(project.OwnerRating?.Value, support);
        if (label is not null && rating is not null)
        {
            return $"{label} ({rating})";
        }

        return rating ?? label;
    }

    private static string? RenderCount(
        int? count, string? countText, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable)
        {
            return null;
        }

        if (count is null && string.IsNullOrWhiteSpace(countText))
        {
            return support == FieldSupport.Full ? Placeholder.Unknown : null;
        }

        var value = count?.ToString(CultureInfo.InvariantCulture) ?? countText!;
        var rendered = Iso(value);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderText(string? value, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var rendered = Iso(value);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

    private static string? RenderSkills(CachedProject project, FieldSupport support)
    {
        if (support == FieldSupport.Unavailable || project.Skills.Count == 0)
        {
            return null;
        }

        var joined = string.Join(", ", project.Skills.Take(5).Select(s => s.Primitive.Value));
        var rendered = Iso(joined);
        return support == FieldSupport.Partial ? rendered + " ~" : rendered;
    }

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
