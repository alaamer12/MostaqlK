using System.Globalization;
using MostaqlK.Core.Business;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Utilities;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class LanguageDictionaryTests
{
    [Fact]
    public void Text_normalization_to_ascii_digits_handles_all_scripts_and_zero_allocates_on_ascii()
    {
        const string ascii = "Budget 1500 - 3000 USD";
        string result = TextNormalization.ToAsciiDigits(ascii);
        Assert.True(ReferenceEquals(ascii, result));

        Assert.Equal(string.Empty, TextNormalization.ToAsciiDigits(null));
        Assert.Equal(string.Empty, TextNormalization.ToAsciiDigits(string.Empty));

        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("٠١٢٣٤٥٦٧٨٩")); // Arabic-Indic
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("۰۱۲۳۴۵۶۷۸۹")); // Extended Arabic-Indic / Persian
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("०१२३४५६७८९")); // Devanagari
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("๐๑๒๓๔๕๖๗๘๙")); // Thai
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("০১২৩৪৫৬৭৮৯")); // Bengali
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits("０１２３４５６７８９")); // Fullwidth
        Assert.Equal("Budget 150 - 300", TextNormalization.ToAsciiDigits("Budget १५० - ๓๐๐"));
    }

    [Fact]
    public void Text_normalization_strip_bidi_controls_and_fold_unicode_diacritics_cover_latin_and_bidi()
    {
        const string clean = "Plain text 123";
        Assert.True(ReferenceEquals(clean, TextNormalization.StripBidiControls(clean)));

        string withControls = "\uFEFF\u200F\u202AHello\u202C\u200B \u2066World\u2069\u200E";
        Assert.Equal("Hello World", TextNormalization.StripBidiControls(withControls));

        Assert.Equal(
            "Prilis zlutoucky kun upel dabelske ody",
            TextNormalization.FoldUnicodeDiacritics("Příliš žluťoučký kůň úpěl ďábelské ódy"));
        Assert.Equal(
            "Creme brulee oeuf oeuf",
            TextNormalization.FoldUnicodeDiacritics("Crème brûlée œuf Œuf"));
        Assert.Equal(
            "Grosse Strasse ss",
            TextNormalization.FoldUnicodeDiacritics("Große Straße ẞ"));
        Assert.Equal(
            "lodz oresund dakovo aegir",
            TextNormalization.FoldUnicodeDiacritics("Łódź øresund Đakovo ægir"));
        Assert.Equal(
            "100 USD",
            TextNormalization.FoldUnicodeDiacritics("\u200F100\u200E USD\uFEFF"));
    }

    [Fact]
    public void Decimal_range_parser_supports_strict_space_and_nbsp_thousands_without_merging_short_pairs()
    {
        Assert.Equal(new DecimalRange(1500m, 3000m), DecimalRangeParser.TryParseRange("1 500 - 3 000 Kč"));
        Assert.Equal(new DecimalRange(1500m, 3000m), DecimalRangeParser.TryParseRange("1\u00A0500 - 3\u202F000"));
        Assert.Equal(new DecimalRange(1500000.50m, 1500000.50m), DecimalRangeParser.TryParseRange("1 500 000.50"));
        Assert.Equal(new DecimalRange(250m, 500m), DecimalRangeParser.TryParseRange("500 - 250 $"));
        Assert.Equal(new DecimalRange(10m, 25m), DecimalRangeParser.TryParseRange("10 25"));
        Assert.Equal(new DecimalRange(1m, 2345m), DecimalRangeParser.TryParseRange("1 2345"));
        Assert.Equal(new DecimalRange(150m, 300m), DecimalRangeParser.TryParseRange("१५० - ๓๐๐"));
    }

    [Fact]
    public void String_normalization_and_field_inference_stem_preserve_existing_semantics()
    {
        Assert.Equal("15 يوما 2024", StringNormalization.ToAsciiDigits("١٥ يوما ۲۰۲۴"));
        Assert.Equal("الميزانيه", StringNormalization.NormalizeLabel("  المِيزَانِيَّةُ:  "));
        Assert.Equal("متاح", StringNormalization.NormalizeLabel("مُتَاح"));
        Assert.Equal("مشروع", FieldInferenceEngine.Stem("المَشْرُوعُ:"));
        Assert.Equal("عروض", FieldInferenceEngine.Stem("عُرُوض"));
    }

    [Fact]
    public void Language_dictionary_resolves_fallback_chain_and_stops_on_cycles()
    {
        IReadOnlyList<LanguageTag> defaultChain = LanguageDictionaryService.Default.ResolveFallbackChain(LanguageTag.From(PlainString.From("ar-eg")));
        Assert.Equal(
            [LanguageTag.From(PlainString.From("ar-eg")), LanguageTag.Arabic, LanguageTag.Root],
            defaultChain);

        var tagA = LanguageTag.From(PlainString.From("xx"));
        var tagB = LanguageTag.From(PlainString.From("yy"));
        var cyclicService = LanguageDictionaryService.Default.WithPacks(
            new LanguagePack(tagA, parentOverride: tagB),
            new LanguagePack(tagB, parentOverride: tagA));

        IReadOnlyList<LanguageTag> cyclicChain = cyclicService.ResolveFallbackChain(tagA);
        Assert.Equal([tagA, tagB, LanguageTag.Root], cyclicChain);
        Assert.Equal([LanguageTag.Root], cyclicService.ResolveFallbackChain(default));
    }

    [Fact]
    public void Language_dictionary_normalizes_arabic_and_latin_text_via_pack_rules()
    {
        LanguageDictionaryService svc = LanguageDictionaryService.Default;

        string arNormalized = svc.NormalizeText("  \u200F١٠٠\u0640  بالسَّاعَةِ  إلى  مؤتمن  ", LanguageTag.Arabic);
        Assert.Equal("100 بالساعه الي موتمن", arNormalized);

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            string enNormalized = svc.NormalizeText("  III  Große   Strasse  ", LanguageTag.English);
            Assert.Equal("iii grosse strasse", enNormalized);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Language_dictionary_matches_vocabularies_and_benign_tokens()
    {
        LanguageDictionaryService svc = LanguageDictionaryService.Default;

        Assert.True(svc.MatchesVocabulary("غير محدد", VocabularyCategory.QualitativeBudget, LanguageTag.Arabic));
        Assert.True(svc.MatchesVocabulary("To Be Determined", VocabularyCategory.QualitativeBudget, LanguageTag.Arabic));
        Assert.True(svc.MatchesVocabulary("150 بالساعة", VocabularyCategory.HourlyMarker, LanguageTag.Arabic));
        Assert.True(svc.MatchesVocabulary("$40 /hr", VocabularyCategory.HourlyMarker, LanguageTag.English));
        Assert.True(svc.MatchesVocabulary("شهريا", VocabularyCategory.RecurringMarker, LanguageTag.Arabic, exactMatch: true));
        Assert.True(svc.MatchesVocabulary("أضف أول عرض", VocabularyCategory.ZeroProposalMarker, LanguageTag.Arabic));
        Assert.False(svc.MatchesVocabulary("10 bids", VocabularyCategory.ZeroProposalMarker, LanguageTag.English));
        Assert.True(svc.MatchesVocabulary("لم يحسب بعد", VocabularyCategory.CompletionPlaceholder, LanguageTag.Arabic));
        Assert.True(svc.MatchesVocabulary("جيد جداً", VocabularyCategory.QualitativeCompletion, LanguageTag.Arabic));

        Assert.True(svc.IsBenignUppercaseToken("TBD", LanguageTag.English));
        Assert.True(svc.IsBenignUppercaseToken("MAX", LanguageTag.Arabic));
        Assert.False(svc.IsBenignUppercaseToken("GBP", LanguageTag.English));
    }

    [Theory]
    [InlineData("$250", "en", "USD", false, false, true)]
    [InlineData("150 USD", "en", "USD", false, false, true)]
    [InlineData("100 - 250 ر.س", "ar", "SAR", false, false, true)]
    [InlineData("200 ريال", "ar", "SAR", false, false, true)]
    [InlineData("١٠٠ - ٢٠٠ ج.م", "ar", "EGP", false, false, true)]
    [InlineData("500 جنيه", "ar", "EGP", false, false, true)]
    [InlineData("€500", "en", "EUR", false, false, true)]
    [InlineData("300 يورو", "ar", "EUR", false, false, true)]
    [InlineData("100 TBD", "en", null, false, false, false)]
    [InlineData("european market", "en", null, false, false, false)]
    [InlineData("sarcastic note", "en", null, false, false, false)]
    [InlineData("£100", "en", null, true, false, false)]
    [InlineData("100 GBP", "en", null, true, false, false)]
    [InlineData("$100 - 200 EUR", "en", null, false, true, false)]
    [InlineData("100 ريال أو 50 دولار", "ar", null, false, true, false)]
    public void Language_dictionary_resolves_currencies_and_detects_contradictions_or_unknowns(
        string raw,
        string langTag,
        string? expectedIso,
        bool expectedUnrecognized,
        bool expectedContradictory,
        bool expectedResolved)
    {
        bool ok = LanguageDictionaryService.Default.TryResolveCurrency(
            raw,
            LanguageTag.From(PlainString.From(langTag)),
            out CurrencyIso? currency,
            out bool hasUnrecognized,
            out bool hasContradictory);

        Assert.Equal(expectedResolved, ok);
        Assert.Equal(expectedIso, currency?.ToString());
        Assert.Equal(expectedUnrecognized, hasUnrecognized);
        Assert.Equal(expectedContradictory, hasContradictory);
    }

    [Fact]
    public void Built_in_language_packs_supply_complete_arabic_and_english_labels()
    {
        LanguageDictionaryService svc = LanguageDictionaryService.Default;

        Assert.Equal(3, BuiltInLanguagePacks.All.Count);

        foreach (FieldKey field in FieldKey.AllStandardFields)
        {
            LabelKey key = LabelKey.From(PlainString.From($"field.{field.ToString()}"));
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(key), $"Missing EN label for {key}");
            Assert.True(BuiltInLanguagePacks.ArabicLanguagePack.Labels.ContainsKey(key), $"Missing AR label for {key}");
            Assert.False(Presence.IsBlank(svc.ResolveLabel(key, LanguageTag.English)));
            Assert.False(Presence.IsBlank(svc.ResolveLabel(key, LanguageTag.Arabic)));
        }

        foreach (SectionKey section in SectionKey.AllStandardSections)
        {
            LabelKey key = LabelKey.From(PlainString.From($"section.{section.ToString()}"));
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(key), $"Missing EN label for {key}");
            Assert.True(BuiltInLanguagePacks.ArabicLanguagePack.Labels.ContainsKey(key), $"Missing AR label for {key}");
            Assert.Equal(DetailSchemaRenderer.SectionTitleAr(section.ToString()), svc.ResolveLabel(key, LanguageTag.Arabic));
        }

        foreach (CapabilityDeclaration cap in CapabilityCatalog.BaselineDefinitions)
        {
            LabelKey key = LabelKey.From(PlainString.From($"cap.{cap.Id.ToString()}"));
            Assert.Equal(cap.ResolveLabel(LanguageTag.English).Value, svc.ResolveLabel(key, LanguageTag.English));
            Assert.Equal(cap.ResolveLabel(LanguageTag.Arabic).Value, svc.ResolveLabel(key, LanguageTag.Arabic));
        }

        foreach (BudgetBandSpec band in BudgetBandProfile.Profiles)
        {
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(band.LabelKey), $"Missing EN label for {band.LabelKey}");
            Assert.Equal(BudgetBandProfile.ResolveLabel(band.BandKey, LanguageTag.Arabic).Value, svc.ResolveLabel(band.LabelKey, LanguageTag.Arabic));
        }

        LabelKey undeclared = LabelKey.From(PlainString.From("custom.missing_key"));
        Assert.Equal("custom.missing_key", svc.ResolveLabel(undeclared, LanguageTag.Arabic));
    }

    [Fact]
    public void Language_dictionary_supports_ocp_pack_registration_without_mutating_default()
    {
        LanguageTag customLang = LanguageTag.From(PlainString.From("zz-test"));
        LabelKey customLabel = LabelKey.From(PlainString.From("field.budget"));
        var customPack = new LanguagePack(
            tag: customLang,
            vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<string>>
            {
                [VocabularyCategory.QualitativeBudget] = ["dohodou"],
            },
            currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
            {
                ["kc"] = CurrencyIso.From(PlainString.From("CZK")),
                ["kč"] = CurrencyIso.From(PlainString.From("CZK")),
            },
            labels: new Dictionary<LabelKey, string>
            {
                [customLabel] = "Rozpocet",
            });

        LanguageDictionaryService extended = LanguageDictionaryService.Default.WithPacks(customPack);

        Assert.Equal("Rozpocet", extended.ResolveLabel(customLabel, customLang));
        Assert.Equal("Title", extended.ResolveLabel(LabelKey.From(PlainString.From("field.title")), customLang));
        Assert.True(extended.MatchesVocabulary("Cena dohodou", VocabularyCategory.QualitativeBudget, customLang));
        Assert.True(extended.TryResolveCurrency("1 500 - 3 000 Kč", customLang, out CurrencyIso? czk, out bool unrecognized, out bool contradictory));
        Assert.Equal(CurrencyIso.From(PlainString.From("CZK")), czk);
        Assert.False(unrecognized);
        Assert.False(contradictory);

        // Default remains unmodified and ships only UniversalRoot + English + Arabic.
        Assert.Equal("Budget", LanguageDictionaryService.Default.ResolveLabel(customLabel, customLang));
    }
}
