using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Thread-safe, immutable Open/Closed language tree service resolving fallback chains,
/// orthographic text normalization, vocabulary matching, currency detection, and localized labels.
/// </summary>
public sealed partial class LanguageDictionaryService
{
    private static readonly char[] WordTrimChars =
    [
        ':',
        '\uFF1A',
        '\u061B',
        ';',
        '.',
        '\u060C',
        ',',
        '-',
        '\u2013',
        '\u2014',
        ' ',
    ];

    private readonly FrozenDictionary<LanguageTag, ILanguagePack> _packs;

    [GeneratedRegex(@"\b([A-Z]{3})\b", RegexOptions.CultureInvariant)]
    private static partial Regex UppercaseThreeLetterCodePattern();

    /// <summary>
    /// Default immutable dictionary service seeded with <see cref="BuiltInLanguagePacks.All"/>.
    /// </summary>
    public static LanguageDictionaryService Default { get; } = new(BuiltInLanguagePacks.All);

    /// <summary>
    /// Initializes a <see cref="LanguageDictionaryService"/> from <paramref name="packs"/>.
    /// When multiple packs share a <see cref="LanguageTag"/>, later entries override earlier ones.
    /// </summary>
    public LanguageDictionaryService(IEnumerable<ILanguagePack> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);

        var merged = new Dictionary<LanguageTag, ILanguagePack>();
        foreach (ILanguagePack pack in packs)
        {
            ArgumentNullException.ThrowIfNull(pack);
            merged[pack.Tag] = pack;
        }

        _packs = merged.ToFrozenDictionary();
    }

    /// <summary>
    /// Returns a new <see cref="LanguageDictionaryService"/> with <paramref name="packs"/>
    /// added or replacing existing packs with matching <see cref="ILanguagePack.Tag"/>.
    /// </summary>
    public LanguageDictionaryService WithPacks(params ILanguagePack[] packs) =>
        WithPacks((IEnumerable<ILanguagePack>)packs);

    /// <summary>
    /// Returns a new <see cref="LanguageDictionaryService"/> with <paramref name="packs"/>
    /// added or replacing existing packs with matching <see cref="ILanguagePack.Tag"/>.
    /// </summary>
    public LanguageDictionaryService WithPacks(IEnumerable<ILanguagePack> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);

        var merged = new Dictionary<LanguageTag, ILanguagePack>(_packs);
        foreach (ILanguagePack pack in packs)
        {
            ArgumentNullException.ThrowIfNull(pack);
            merged[pack.Tag] = pack;
        }

        return new LanguageDictionaryService(merged.Values);
    }

    /// <summary>
    /// Resolves the ordered fallback chain from <paramref name="tag"/> through explicit
    /// <see cref="ILanguagePack.ParentOverride"/> or <see cref="LanguageTag.Parent"/> up to
    /// <see cref="LanguageTag.Root"/>, guarding against cycles.
    /// </summary>
    public IReadOnlyList<LanguageTag> ResolveFallbackChain(LanguageTag tag)
    {
        if (Presence.IsBlank(tag.ToString()))
        {
            return [LanguageTag.Root];
        }

        var chain = new List<LanguageTag>();
        var visited = new HashSet<LanguageTag>();
        LanguageTag? current = tag;

        while (current is { } active && !Presence.IsBlank(active.ToString()) && visited.Add(active))
        {
            chain.Add(active);
            if (active == LanguageTag.Root)
            {
                break;
            }

            LanguageTag? next = _packs.TryGetValue(active, out ILanguagePack? pack) && pack.ParentOverride is { } overridden
                ? overridden
                : active.Parent;

            if (next is { } nextTag && visited.Contains(nextTag))
            {
                break;
            }

            current = next;
        }

        if (!visited.Contains(LanguageTag.Root))
        {
            chain.Add(LanguageTag.Root);
        }

        return chain;
    }

    /// <summary>
    /// Normalizes <paramref name="raw"/> for <paramref name="language"/>: converts Unicode digits to
    /// ASCII, folds Unicode diacritics and BiDi controls, applies pack strip/replacement rules across
    /// the fallback chain, collapses whitespace, and applies <see cref="TextNormalization.CanonicalKey"/>.
    /// </summary>
    public string NormalizeText(string? raw, LanguageTag language)
    {
        if (Presence.IsBlank(raw))
        {
            return string.Empty;
        }

        string asciiDigits = TextNormalization.ToAsciiDigits(raw);
        string folded = TextNormalization.FoldUnicodeDiacritics(asciiDigits);
        if (folded.Length == 0)
        {
            return string.Empty;
        }

        var stripChars = new HashSet<char>();
        var replacements = new Dictionary<char, string>();
        foreach (LanguageTag tag in ResolveFallbackChain(language))
        {
            if (!_packs.TryGetValue(tag, out ILanguagePack? pack))
            {
                continue;
            }

            foreach (char strip in pack.StripCharacters)
            {
                stripChars.Add(strip);
            }

            foreach ((char key, string replacement) in pack.CharacterReplacements)
            {
                replacements.TryAdd(key, replacement);
            }
        }

        var builder = new StringBuilder(folded.Length);
        bool lastWasSpace = false;

        for (int i = 0; i < folded.Length; i++)
        {
            char c = folded[i];
            if (stripChars.Contains(c))
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            lastWasSpace = false;
            if (replacements.TryGetValue(c, out string? replacement))
            {
                builder.Append(replacement);
            }
            else
            {
                builder.Append(c);
            }
        }

        return TextNormalization.CanonicalKey(builder.ToString());
    }

    /// <summary>
    /// Checks whether <paramref name="raw"/> matches any entry in <paramref name="category"/> across
    /// the fallback chain for <paramref name="language"/> plus <see cref="LanguageTag.English"/> and
    /// <see cref="LanguageTag.Root"/>.
    /// </summary>
    public bool MatchesVocabulary(
        string? raw,
        VocabularyCategory category,
        LanguageTag language,
        bool exactMatch = false)
    {
        if (Presence.IsBlank(raw))
        {
            return false;
        }

        string normalizedInput = NormalizeText(raw, language);
        if (normalizedInput.Length == 0)
        {
            return false;
        }

        foreach (ILanguagePack pack in EnumerateLookupPacks(language))
        {
            if (!pack.Vocabularies.TryGetValue(category, out IReadOnlyList<string>? terms))
            {
                continue;
            }

            for (int i = 0; i < terms.Count; i++)
            {
                string normalizedTerm = NormalizeText(terms[i], language);
                if (normalizedTerm.Length == 0)
                {
                    continue;
                }

                if (exactMatch)
                {
                    if (string.Equals(normalizedInput, normalizedTerm, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                else if (normalizedInput.Contains(normalizedTerm, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="token"/> matches a benign uppercase
    /// non-currency abbreviation (e.g. <c>TBD</c>, <c>MAX</c>) for <paramref name="language"/>.
    /// </summary>
    public bool IsBenignUppercaseToken(string token, LanguageTag language) =>
        !Presence.IsBlank(token)
        && MatchesVocabulary(token, VocabularyCategory.BenignUppercaseToken, language, exactMatch: true);

    /// <summary>
    /// Resolves an explicit currency token from <paramref name="raw"/> using registered currency tokens
    /// across <paramref name="language"/>'s fallback chain plus <see cref="LanguageTag.English"/> and
    /// <see cref="LanguageTag.Root"/>, flagging unrecognized tokens or contradictory currencies.
    /// </summary>
    public bool TryResolveCurrency(
        string? raw,
        LanguageTag language,
        out CurrencyIso? currency,
        out bool hasUnrecognizedToken,
        out bool hasContradictoryCurrencies)
    {
        currency = null;
        hasUnrecognizedToken = false;
        hasContradictoryCurrencies = false;

        if (Presence.IsBlank(raw))
        {
            return false;
        }

        var tokenMap = new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase);
        var normalizedTokenMap = new Dictionary<string, CurrencyIso>(StringComparer.Ordinal);
        foreach (ILanguagePack pack in EnumerateLookupPacks(language))
        {
            foreach ((string token, CurrencyIso iso) in pack.CurrencyTokens)
            {
                tokenMap.TryAdd(token, iso);
                string normalizedToken = NormalizeText(token, language);
                if (normalizedToken.Length > 0)
                {
                    normalizedTokenMap.TryAdd(normalizedToken, iso);
                }
            }
        }

        string normalizedInput = NormalizeText(raw, language);
        var recognized = new HashSet<CurrencyIso>();

        foreach ((string normalizedToken, CurrencyIso iso) in normalizedTokenMap)
        {
            if (IsAsciiLetterToken(normalizedToken))
            {
                if (ContainsWordToken(normalizedInput, normalizedToken))
                {
                    recognized.Add(iso);
                }
            }
            else if (normalizedInput.Contains(normalizedToken, StringComparison.Ordinal))
            {
                recognized.Add(iso);
            }
        }

        if (recognized.Count > 1)
        {
            hasContradictoryCurrencies = true;
            return false;
        }

        bool hasUnrecognizedSymbol = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '\uFFFD' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol)
            {
                string symbol = c.ToString();
                if (!tokenMap.ContainsKey(symbol))
                {
                    hasUnrecognizedSymbol = true;
                    break;
                }
            }
        }

        bool hasUnrecognizedIsoCode = false;
        foreach (Match match in UppercaseThreeLetterCodePattern().Matches(raw))
        {
            string code = match.Groups[1].Value;
            string normalizedCode = NormalizeText(code, language);
            if (normalizedTokenMap.ContainsKey(normalizedCode) || tokenMap.ContainsKey(code))
            {
                continue;
            }

            if (!IsBenignUppercaseToken(code, language))
            {
                hasUnrecognizedIsoCode = true;
                break;
            }
        }

        if (hasUnrecognizedSymbol || hasUnrecognizedIsoCode)
        {
            hasUnrecognizedToken = true;
            return false;
        }

        if (recognized.Count == 1)
        {
            currency = recognized.First();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves a localized label for <paramref name="key"/> by walking
    /// <see cref="ResolveFallbackChain"/>, then <see cref="LanguageTag.English"/>, then
    /// <see cref="LanguageTag.Root"/>, falling back to <see cref="LabelKey.Value"/> when undeclared.
    /// </summary>
    public string ResolveLabel(LabelKey key, LanguageTag language)
    {
        if (Presence.IsBlank(key.ToString()))
        {
            return string.Empty;
        }

        foreach (ILanguagePack pack in EnumerateLookupPacks(language))
        {
            if (pack.Labels.TryGetValue(key, out string? label) && !Presence.IsBlank(label))
            {
                return label;
            }
        }

        return key.ToString();
    }

    /// <summary>
    /// Resolves a lexical proposal word expression (for example singular or dual words) to
    /// an exact count across the fallback chain for <paramref name="language"/>.
    /// </summary>
    public int? TryResolveProposalWordCount(string? raw, LanguageTag language) =>
        TryResolveLexicalNumericRule(raw, language, static pack => pack.ProposalWordCounts);

    /// <summary>
    /// Resolves a lexical duration word expression (for example "يوم واحد" or "two weeks") to
    /// an exact day count across the fallback chain for <paramref name="language"/>.
    /// </summary>
    public int? TryResolveDurationWordDays(string? raw, LanguageTag language) =>
        TryResolveLexicalNumericRule(raw, language, static pack => pack.DurationWordDays);

    /// <summary>
    /// Resolves the unit-to-days conversion scale for numeric duration text using registered
    /// <see cref="VocabularyCategory.HourlyMarker"/> and <see cref="ILanguagePack.DurationUnitScales"/>
    /// across the fallback chain for <paramref name="language"/>, defaulting to <see cref="DurationUnitScale.Daily"/>.
    /// </summary>
    public DurationUnitScale ResolveDurationUnitScale(string? raw, LanguageTag language)
    {
        if (Presence.IsBlank(raw))
        {
            return DurationUnitScale.Daily;
        }

        if (MatchesVocabulary(raw, VocabularyCategory.HourlyMarker, language))
        {
            return DurationUnitScale.Hourly;
        }

        string normalizedInput = NormalizeText(raw, language);
        if (normalizedInput.Length == 0)
        {
            return DurationUnitScale.Daily;
        }

        foreach (ILanguagePack pack in EnumerateLookupPacks(language))
        {
            if (pack.DurationUnitScales.Count == 0)
            {
                continue;
            }

            List<(string Token, DurationUnitScale Scale)> candidates = new(pack.DurationUnitScales.Count);
            foreach ((string token, DurationUnitScale scale) in pack.DurationUnitScales)
            {
                string normalizedToken = NormalizeText(token, language);
                if (normalizedToken.Length > 0)
                {
                    candidates.Add((normalizedToken, scale));
                }
            }

            candidates.Sort(static (left, right) =>
            {
                int byLength = right.Token.Length.CompareTo(left.Token.Length);
                return byLength != 0
                    ? byLength
                    : string.CompareOrdinal(left.Token, right.Token);
            });

            for (int i = 0; i < candidates.Count; i++)
            {
                if (normalizedInput.Contains(candidates[i].Token, StringComparison.Ordinal))
                {
                    return candidates[i].Scale;
                }
            }
        }

        return DurationUnitScale.Daily;
    }

    private int? TryResolveLexicalNumericRule(
        string? raw,
        LanguageTag language,
        Func<ILanguagePack, IReadOnlyDictionary<string, LexicalNumericRule>> selector)
    {
        if (Presence.IsBlank(raw))
        {
            return null;
        }

        string normalizedInput = NormalizeText(raw, language);
        if (normalizedInput.Length == 0)
        {
            return null;
        }

        string trimmedWord = normalizedInput.Trim(WordTrimChars);
        foreach (ILanguagePack pack in EnumerateLookupPacks(language))
        {
            IReadOnlyDictionary<string, LexicalNumericRule> rules = selector(pack);
            if (rules.Count == 0)
            {
                continue;
            }

            List<(string Phrase, LexicalNumericRule Rule)> candidates = new(rules.Count);
            foreach ((string phrase, LexicalNumericRule rule) in rules)
            {
                string normalizedPhrase = NormalizeText(phrase, language);
                if (normalizedPhrase.Length > 0)
                {
                    candidates.Add((normalizedPhrase, rule));
                }
            }

            candidates.Sort(static (left, right) =>
            {
                int byLength = right.Phrase.Length.CompareTo(left.Phrase.Length);
                return byLength != 0
                    ? byLength
                    : string.CompareOrdinal(left.Phrase, right.Phrase);
            });

            for (int i = 0; i < candidates.Count; i++)
            {
                (string normalizedPhrase, LexicalNumericRule rule) = candidates[i];
                bool matched = rule.WholeTextOnly
                    ? string.Equals(trimmedWord, normalizedPhrase, StringComparison.Ordinal)
                    : normalizedInput.Contains(normalizedPhrase, StringComparison.Ordinal);
                if (matched)
                {
                    return rule.Value;
                }
            }
        }

        return null;
    }

    private IEnumerable<ILanguagePack> EnumerateLookupPacks(LanguageTag language)
    {
        var seen = new HashSet<LanguageTag>();

        foreach (LanguageTag tag in ResolveFallbackChain(language))
        {
            if (seen.Add(tag) && _packs.TryGetValue(tag, out ILanguagePack? pack))
            {
                yield return pack;
            }
        }

        if (seen.Add(LanguageTag.English) && _packs.TryGetValue(LanguageTag.English, out ILanguagePack? englishPack))
        {
            yield return englishPack;
        }

        if (seen.Add(LanguageTag.Root) && _packs.TryGetValue(LanguageTag.Root, out ILanguagePack? rootPack))
        {
            yield return rootPack;
        }
    }

    private static bool IsAsciiLetterToken(string token)
    {
        for (int i = 0; i < token.Length; i++)
        {
            if (!char.IsAsciiLetter(token[i]))
            {
                return false;
            }
        }

        return token.Length > 0;
    }

    private static bool ContainsWordToken(string haystack, string token)
    {
        int startIndex = 0;
        while (startIndex <= haystack.Length - token.Length)
        {
            int idx = haystack.IndexOf(token, startIndex, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            bool leftOk = idx == 0 || !char.IsLetter(haystack[idx - 1]);
            int afterIdx = idx + token.Length;
            bool rightOk = afterIdx >= haystack.Length || !char.IsLetter(haystack[afterIdx]);
            if (leftOk && rightOk)
            {
                return true;
            }

            startIndex = idx + 1;
        }

        return false;
    }
}
