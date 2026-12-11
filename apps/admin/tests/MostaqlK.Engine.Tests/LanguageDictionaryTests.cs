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
        string result = TextNormalization.ToAsciiDigits(PlainString.From(ascii)).Value;
        Assert.True(ReferenceEquals(ascii, result));

        Assert.Equal(string.Empty, TextNormalization.ToAsciiDigits(null).Value);
        Assert.Equal(string.Empty, TextNormalization.ToAsciiDigits(PlainString.From(string.Empty)).Value);

        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("٠١٢٣٤٥٦٧٨٩")).Value); // Arabic-Indic
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("۰۱۲۳۴۵۶۷۸۹")).Value); // Extended Arabic-Indic / Persian
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("०१२३४५६७८९")).Value); // Devanagari
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("๐๑๒๓๔๕๖๗๘๙")).Value); // Thai
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("০১২৩৪৫৬৭৮৯")).Value); // Bengali
        Assert.Equal("0123456789", TextNormalization.ToAsciiDigits(PlainString.From("０１２３４５６７８９")).Value); // Fullwidth
        Assert.Equal("Budget 150 - 300", TextNormalization.ToAsciiDigits(PlainString.From("Budget १५० - ๓๐๐")).Value);
    }

    [Fact]
    public void Text_normalization_strip_bidi_controls_and_fold_unicode_diacritics_cover_latin_and_bidi()
    {
        const string clean = "Plain text 123";
        Assert.True(ReferenceEquals(clean, TextNormalization.StripBidiControls(PlainString.From(clean)).Value));

        string withControls = "\uFEFF\u200F\u202AHello\u202C\u200B \u2066World\u2069\u200E";
        Assert.Equal("Hello World", TextNormalization.StripBidiControls(PlainString.From(withControls)).Value);

        Assert.Equal(
            "Prilis zlutoucky kun upel dabelske ody",
            TextNormalization.FoldUnicodeDiacritics(PlainString.From("Příliš žluťoučký kůň úpěl ďábelské ódy")).Value);
        Assert.Equal(
            "Creme brulee oeuf oeuf",
            TextNormalization.FoldUnicodeDiacritics(PlainString.From("Crème brûlée œuf Œuf")).Value);
        Assert.Equal(
            "Grosse Strasse ss",
            TextNormalization.FoldUnicodeDiacritics(PlainString.From("Große Straße ẞ")).Value);
        Assert.Equal(
            "lodz oresund dakovo aegir",
            TextNormalization.FoldUnicodeDiacritics(PlainString.From("Łódź øresund Đakovo ægir")).Value);
        Assert.Equal(
            "100 USD",
            TextNormalization.FoldUnicodeDiacritics(PlainString.From("\u200F100\u200E USD\uFEFF")).Value);
    }

    [Fact]
    public void Decimal_range_parser_supports_strict_space_and_nbsp_thousands_without_merging_short_pairs()
    {
        Assert.Equal(new DecimalRange(1500m, 3000m), DecimalRangeParser.TryParseRange(PlainString.From("1 500 - 3 000 Kč")));
        Assert.Equal(new DecimalRange(1500m, 3000m), DecimalRangeParser.TryParseRange(PlainString.From("1\u00A0500 - 3\u202F000")));
        Assert.Equal(new DecimalRange(1500000.50m, 1500000.50m), DecimalRangeParser.TryParseRange(PlainString.From("1 500 000.50")));
        Assert.Equal(new DecimalRange(250m, 500m), DecimalRangeParser.TryParseRange(PlainString.From("500 - 250 $")));
        Assert.Equal(new DecimalRange(10m, 25m), DecimalRangeParser.TryParseRange(PlainString.From("10 25")));
        Assert.Equal(new DecimalRange(1m, 2345m), DecimalRangeParser.TryParseRange(PlainString.From("1 2345")));
        Assert.Equal(new DecimalRange(150m, 300m), DecimalRangeParser.TryParseRange(PlainString.From("१५० - ๓๐๐")));
    }

    [Fact]
    public void String_normalization_and_field_inference_stem_preserve_existing_semantics()
    {
        Assert.Equal("15 يوما 2024", StringNormalization.ToAsciiDigits(PlainString.From("١٥ يوما ۲۰۲۴")).Value);
        Assert.Equal("الميزانيه", StringNormalization.NormalizeLabel(PlainString.From("  المِيزَانِيَّةُ:  ")).Value);
        Assert.Equal("متاح", StringNormalization.NormalizeLabel(PlainString.From("مُتَاح")).Value);
        Assert.Equal("مشروع", FieldInferenceEngine.Stem(PlainString.From("المَشْرُوعُ:")).Value);
        Assert.Equal("عروض", FieldInferenceEngine.Stem(PlainString.From("عُرُوض")).Value);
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

        string arNormalized = svc.NormalizeText(PlainString.From("  \u200F١٠٠\u0640  بالسَّاعَةِ  إلى  مؤتمن  "), LanguageTag.Arabic).Value;
        Assert.Equal("100 بالساعه الي موتمن", arNormalized);

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            string enNormalized = svc.NormalizeText(PlainString.From("  III  Große   Strasse  "), LanguageTag.English).Value;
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

        Assert.True(svc.MatchesVocabulary(PlainString.From("غير محدد"), VocabularyCategory.QualitativeBudget, LanguageTag.Arabic).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("To Be Determined"), VocabularyCategory.QualitativeBudget, LanguageTag.Arabic).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("150 بالساعة"), VocabularyCategory.HourlyMarker, LanguageTag.Arabic).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("$40 /hr"), VocabularyCategory.HourlyMarker, LanguageTag.English).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("شهريا"), VocabularyCategory.RecurringMarker, LanguageTag.Arabic, exactMatch: PlainBool.True).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("أضف أول عرض"), VocabularyCategory.ZeroProposalMarker, LanguageTag.Arabic).Value);
        Assert.False(svc.MatchesVocabulary(PlainString.From("10 bids"), VocabularyCategory.ZeroProposalMarker, LanguageTag.English).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("لم يحسب بعد"), VocabularyCategory.CompletionPlaceholder, LanguageTag.Arabic).Value);
        Assert.True(svc.MatchesVocabulary(PlainString.From("جيد جداً"), VocabularyCategory.QualitativeCompletion, LanguageTag.Arabic).Value);

        Assert.True(svc.IsBenignUppercaseToken(PlainString.From("TBD"), LanguageTag.English).Value);
        Assert.True(svc.IsBenignUppercaseToken(PlainString.From("MAX"), LanguageTag.Arabic).Value);
        Assert.False(svc.IsBenignUppercaseToken(PlainString.From("GBP"), LanguageTag.English).Value);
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
    public void Language_dictionary_resolves_currencies_and_detects_contradictions_or_unknowns( // boundary: xUnit MemberData supplies raw literals
        string raw,
        string langTag,
        string? expectedIso,
        bool expectedUnrecognized,
        bool expectedContradictory,
        bool expectedResolved)
    {
        PlainBool ok = LanguageDictionaryService.Default.TryResolveCurrency(
            PlainString.From(raw),
            LanguageTag.From(PlainString.From(langTag)),
            out CurrencyIso? currency,
            out PlainBool hasUnrecognized,
            out PlainBool hasContradictory);

        Assert.Equal(expectedResolved, ok.Value);
        Assert.Equal(expectedIso, currency?.ToString());
        Assert.Equal(expectedUnrecognized, hasUnrecognized.Value);
        Assert.Equal(expectedContradictory, hasContradictory.Value);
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
            Assert.False(Presence.IsBlank(svc.ResolveLabel(key, LanguageTag.English)).Value);
            Assert.False(Presence.IsBlank(svc.ResolveLabel(key, LanguageTag.Arabic)).Value);
        }

        foreach (SectionKey section in SectionKey.AllStandardSections)
        {
            LabelKey key = LabelKey.From(PlainString.From($"section.{section.ToString()}"));
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(key), $"Missing EN label for {key}");
            Assert.True(BuiltInLanguagePacks.ArabicLanguagePack.Labels.ContainsKey(key), $"Missing AR label for {key}");
            Assert.Equal(DetailSchemaRenderer.SectionTitleAr(section.Primitive).Value, svc.ResolveLabel(key, LanguageTag.Arabic).Value);
        }

        foreach (CapabilityDeclaration cap in CapabilityCatalog.BaselineDefinitions)
        {
            LabelKey key = LabelKey.From(PlainString.From($"cap.{cap.Id.ToString()}"));
            Assert.Equal(cap.ResolveLabel(LanguageTag.English).Value, svc.ResolveLabel(key, LanguageTag.English).Value);
            Assert.Equal(cap.ResolveLabel(LanguageTag.Arabic).Value, svc.ResolveLabel(key, LanguageTag.Arabic).Value);
        }

        foreach (BudgetBandSpec band in BudgetBandProfile.Profiles)
        {
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(band.LabelKey), $"Missing EN label for {band.LabelKey}");
            Assert.Equal(BudgetBandProfile.ResolveLabel(band.BandKey, LanguageTag.Arabic).Value, svc.ResolveLabel(band.LabelKey, LanguageTag.Arabic).Value);
        }

        LabelKey undeclared = LabelKey.From(PlainString.From("custom.missing_key"));
        Assert.Equal("custom.missing_key", svc.ResolveLabel(undeclared, LanguageTag.Arabic).Value);
    }

    [Fact]
    public void Language_dictionary_supports_ocp_pack_registration_without_mutating_default()
    {
        LanguageTag customLang = LanguageTag.From(PlainString.From("zz-test"));
        LabelKey customLabel = LabelKey.From(PlainString.From("field.budget"));
        var customPack = new LanguagePack(
            tag: customLang,
            vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>
            {
                [VocabularyCategory.QualitativeBudget] = [NonEmptyString.From(PlainString.From("dohodou"))],
            },
            currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>
            {
                [NonEmptyString.From(PlainString.From("kc"))] = CurrencyIso.From(PlainString.From("CZK")),
                [NonEmptyString.From(PlainString.From("kč"))] = CurrencyIso.From(PlainString.From("CZK")),
            },
            labels: new Dictionary<LabelKey, NonEmptyString>
            {
                [customLabel] = NonEmptyString.From(PlainString.From("Rozpocet")),
            });

        LanguageDictionaryService extended = LanguageDictionaryService.Default.WithPacks(customPack);

        Assert.Equal("Rozpocet", extended.ResolveLabel(customLabel, customLang).Value);
        Assert.Equal("Title", extended.ResolveLabel(LabelKey.From(PlainString.From("field.title")), customLang).Value);
        Assert.True(extended.MatchesVocabulary(PlainString.From("Cena dohodou"), VocabularyCategory.QualitativeBudget, customLang).Value);
        Assert.True(extended.TryResolveCurrency(PlainString.From("1 500 - 3 000 Kč"), customLang, out CurrencyIso? czk, out PlainBool unrecognized, out PlainBool contradictory).Value);
        Assert.Equal(CurrencyIso.From(PlainString.From("CZK")), czk);
        Assert.False(unrecognized.Value);
        Assert.False(contradictory.Value);

        // Default remains unmodified and ships only UniversalRoot + English + Arabic.
        Assert.Equal("Budget", LanguageDictionaryService.Default.ResolveLabel(customLabel, customLang).Value);
    }
}
