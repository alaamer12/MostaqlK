using System.Text.RegularExpressions;
using CsCheck;
using MostaqlK.Core.Formatting;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

// S2699: the assertion IS the boolean property evaluated by CsCheck's
// Gen.Sample — it throws on failure; xUnit sees no Assert by design.
#pragma warning disable S2699

namespace MostaqlK.Engine.Tests;

/// <summary>
/// CsCheck property tests for <see cref="SlugGenerator"/>: the output charset and
/// separator invariants, determinism, ASCII idempotence, and the defined failure
/// modes for blank or punctuation-only titles.
/// </summary>
public sealed class SlugGeneratorPropertyTests
{
    // Output contract (SlugGenerator + Uri.EscapeDataString): ASCII letters/digits,
    // single '-' separators, and %XX uppercase-hex UTF-8 triplets for non-ASCII.
    private static readonly Regex SlugCharset = new(
        @"^(?:[A-Za-z0-9-]|%[0-9A-F]{2})*$",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    // Separator fodder: punctuation, symbols, and whitespace from several scripts.
    // None of these are char.IsLetterOrDigit, so a title drawn only from this pool
    // can never produce a slug.
    private const string TitlePunctuation =
        " -_.,!?'()/:;@#$%^&*+=~`|<>[]{}\\\"'‘’“”،؛؟٪\t\n\r";

    private const string AsciiAlphabet =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private const string AsciiPunctuation = " -_.,!?'()/:;@#$%^&*+=~`|<>[]{}";

    private static readonly Gen<char> TitleChar = Gen.OneOf(
        Gen.Char.AlphaNumeric,
        Gen.Select(Gen.Int[0x00C0, 0x024F], i => (char)i),   // Latin extended letters
        Gen.Select(Gen.Int[0x0621, 0x064A], i => (char)i),   // Arabic letters
        Gen.Select(Gen.Int[0x0660, 0x0669], i => (char)i),   // Arabic-Indic digits
        Gen.Select(Gen.Int[0x0905, 0x0939], i => (char)i),   // Devanagari letters
        Gen.Select(Gen.Int[0x4E00, 0x9FFF], i => (char)i),   // CJK ideographs
        Gen.Select(Gen.Int[0, TitlePunctuation.Length - 1], i => TitlePunctuation[i]));

    private static readonly Gen<string> TitleText = Gen.String[TitleChar, 0, 48];

    private static readonly Gen<char> AsciiTitleChar = Gen.OneOf(
        Gen.Select(Gen.Int[0, AsciiAlphabet.Length - 1], i => AsciiAlphabet[i]),
        Gen.Select(Gen.Int[0, AsciiPunctuation.Length - 1], i => AsciiPunctuation[i]));

    private static readonly Gen<string> AsciiTitleText = Gen.String[AsciiTitleChar, 0, 48];

    private static readonly Gen<char> PunctuationChar =
        Gen.Select(Gen.Int[0, TitlePunctuation.Length - 1], i => TitlePunctuation[i]);

    private static readonly Gen<string> PunctuationOnlyText = Gen.String[PunctuationChar, 1, 24];

    private static bool TryMakeTitle(string raw, out ProjectTitle title)
    {
        try
        {
            title = ProjectTitle.From(PlainString.From(raw));
            return true;
        }
        catch (ArgumentException)
        {
            title = default;
            return false;
        }
    }

    [Fact]
    public void TryFromTitle_is_total_and_output_matches_slug_charset()
    {
        TitleText.Sample(raw =>
        {
            if (!TryMakeTitle(raw, out ProjectTitle title))
            {
                return true; // blank titles are a defined ProjectTitle creation failure
            }

            bool ok = SlugGenerator.TryFromTitle(title, out UrlSlug slug);
            if (!ok)
            {
                // False is only legitimate when the title carries no letter or digit.
                return !raw.Any(char.IsLetterOrDigit);
            }

            string value = slug.ToString();
            return value.Length > 0
                && SlugCharset.IsMatch(value)
                && !value.Contains("--", StringComparison.Ordinal)
                && !value.StartsWith('-')
                && !value.EndsWith('-');
        });
    }

    [Fact]
    public void TryFromTitle_is_deterministic()
    {
        TitleText.Sample(raw =>
        {
            if (!TryMakeTitle(raw, out ProjectTitle title))
            {
                return true;
            }

            bool ok1 = SlugGenerator.TryFromTitle(title, out UrlSlug slug1);
            bool ok2 = SlugGenerator.TryFromTitle(title, out UrlSlug slug2);
            return ok1 == ok2 && (!ok1 || string.Equals(slug1.ToString(), slug2.ToString(), StringComparison.Ordinal));
        });
    }

    [Fact]
    public void TryFromTitle_ascii_output_is_idempotent()
    {
        AsciiTitleText.Sample(raw =>
        {
            if (!TryMakeTitle(raw, out ProjectTitle title))
            {
                return true;
            }

            if (!SlugGenerator.TryFromTitle(title, out UrlSlug slug1))
            {
                return true; // no letter or digit: defined failure, nothing to re-slug
            }

            // ASCII input percent-encodes nothing, so the slug is pure
            // [A-Za-z0-9-] and feeding it back through the generator must be a fixed point.
            string first = slug1.ToString();
            return TryMakeTitle(first, out ProjectTitle slugTitle)
                && SlugGenerator.TryFromTitle(slugTitle, out UrlSlug slug2)
                && string.Equals(slug2.ToString(), first, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void TryFromTitle_punctuation_only_titles_never_produce_a_slug()
    {
        PunctuationOnlyText.Sample(raw =>
        {
            if (!TryMakeTitle(raw, out ProjectTitle title))
            {
                return true; // whitespace-only: defined ProjectTitle creation failure
            }

            return !SlugGenerator.TryFromTitle(title, out _);
        });
    }
}

#pragma warning restore S2699
