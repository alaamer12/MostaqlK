using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin language conventions for the bot: the default language for new
/// subscribers and the set of languages the built-in copy packs serve. Callbacks
/// and stored tags are validated through <see cref="LanguageTag"/> — never raw strings.
/// </summary>
public static class TelegramLanguages
{
    /// <summary>Language assigned to a brand-new subscriber (product default: Arabic-first).</summary>
    public static LanguageTag NewSubscriberDefault { get; } = LanguageTag.Arabic;

    private static readonly NonEmptyString ArabicName = NonEmptyString.From(PlainString.From("العربية"));
    private static readonly NonEmptyString EnglishName = NonEmptyString.From(PlainString.From("English"));

    /// <summary>Whether <paramref name="tag"/> maps to a shipped copy pack.</summary>
    public static PlainBool IsSupported(LanguageTag tag) =>
        PlainBool.From(tag == LanguageTag.Arabic || tag == LanguageTag.English);

    /// <summary>Canonical wire form (callback data, stored tags) for <paramref name="tag"/>.</summary>
    public static NonEmptyString WireValue(LanguageTag tag) =>
        NonEmptyString.From(PlainString.From(tag.ToString()));

    /// <summary>Native endonym shown on language-picker buttons — locale-invariant.</summary>
    public static NonEmptyString DisplayName(LanguageTag tag) =>
        tag == LanguageTag.Arabic ? ArabicName : EnglishName;

    /// <summary>Parses a BCP-47-ish wire tag into a supported <see cref="LanguageTag"/>, else null.</summary>
    public static LanguageTag? ParseSupported(PlainString? wireTag)
    {
        if (wireTag is not { } raw || !LanguageTag.TryFrom(raw, out var tag))
        {
            return null;
        }

        for (var current = (LanguageTag?)tag; current is { } t; current = t.Parent)
        {
            if (IsSupported(t).Value)
            {
                return t;
            }
        }

        return null;
    }
}
