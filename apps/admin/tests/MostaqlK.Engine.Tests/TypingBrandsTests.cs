using System.Globalization;
using System.Text.Json;
using MostaqlK.Core.Business;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Core.Types.Shapes;

namespace MostaqlK.Engine.Tests;

public sealed class TypingBrandsTests
{
    private static void AssertJsonRoundTrip<T>(T value, string expectedWire)
    {
        string json = JsonSerializer.Serialize(value);
        Assert.Equal($"\"{expectedWire}\"", json);
        T? deserialized = JsonSerializer.Deserialize<T>(json);
        Assert.Equal(value, deserialized);
    }

    [Fact]
    public void Language_tag_validates_format_computes_parents_and_builds_fallback_chain()
    {
        Assert.Equal("root", LanguageTag.Root.Value);
        Assert.Equal("ar", LanguageTag.Arabic.Value);
        Assert.Equal("en", LanguageTag.English.Value);

        LanguageTag regional = LanguageTag.From("  CS-CZ ");
        Assert.Equal("cs-cz", regional.Value);
        Assert.Equal(LanguageTag.From("cs"), regional.Parent);
        Assert.Equal(LanguageTag.Root, regional.Parent?.Parent);
        Assert.Null(LanguageTag.Root.Parent);

        Assert.Equal(
            [LanguageTag.From("cs-cz"), LanguageTag.From("cs"), LanguageTag.Root],
            regional.FallbackChain().ToArray());
        Assert.Equal([LanguageTag.Root], LanguageTag.Root.FallbackChain().ToArray());
        Assert.Empty(default(LanguageTag).FallbackChain().ToArray());

        Assert.True(LanguageTag.TryFrom("zh-Hant-TW", out LanguageTag zh));
        Assert.Equal("zh-hant-tw", zh.Value);
        Assert.Equal(
            [LanguageTag.From("zh-hant-tw"), LanguageTag.From("zh-hant"), LanguageTag.From("zh"), LanguageTag.Root],
            zh.FallbackChain().ToArray());

        foreach (string? bad in new[] { null, "", "   ", "a", "en_US", "ar--eg", "-ar", "ar-", "123" })
        {
            Assert.False(LanguageTag.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => LanguageTag.From(bad!));
        }

        AssertJsonRoundTrip(regional, "cs-cz");
    }

    [Fact]
    public void Label_key_validates_dot_delimited_lowercase_and_roundtrips_json()
    {
        LabelKey fieldKey = LabelKey.From("  Field.Budget  ");
        LabelKey bandKey = LabelKey.From("band.100_499");
        LabelKey capKey = LabelKey.From("cap.bidder_profiles.price_and_duration");

        Assert.Equal("field.budget", fieldKey.Value);
        Assert.Equal("band.100_499", bandKey.Value);
        Assert.Equal("cap.bidder_profiles.price_and_duration", capKey.Value);

        foreach (string? bad in new[] { null, "", "   ", ".field", "field.", "field..budget", "123.abc", "field budget" })
        {
            Assert.False(LabelKey.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => LabelKey.From(bad!));
        }

        AssertJsonRoundTrip(capKey, "cap.bidder_profiles.price_and_duration");
    }

    [Fact]
    public void Field_key_exposes_all_18_standard_fields_and_rejects_invalid_keys()
    {
        Assert.Equal(18, FieldKey.AllStandardFields.Count);
        Assert.Equal(18, FieldKey.AllStandardFields.Distinct().Count());
        Assert.Equal(FieldKey.Budget, FieldKey.From("  BUDGET  "));
        Assert.True(FieldKey.TryFrom("proposal_count", out FieldKey parsed));
        Assert.Equal(FieldKey.ProposalCount, parsed);

        foreach (string? bad in new[] { null, "", "   ", "1budget", "budget-key", "budget.key", "bad key" })
        {
            Assert.False(FieldKey.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => FieldKey.From(bad!));
        }

        AssertJsonRoundTrip(FieldKey.OngoingConversations, "ongoing_conversations");
    }

    [Fact]
    public void Section_key_exposes_all_6_standard_sections_and_roundtrips_json()
    {
        Assert.Equal(6, SectionKey.AllStandardSections.Count);
        Assert.Equal(6, SectionKey.AllStandardSections.Distinct().Count());
        Assert.Equal(SectionKey.Project, SectionKey.From(" Project "));
        Assert.True(SectionKey.TryFrom("executor", out SectionKey parsed));
        Assert.Equal(SectionKey.Executor, parsed);

        foreach (string? bad in new[] { null, "", "   ", "1section", "sec-tion", "sec.tion" })
        {
            Assert.False(SectionKey.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => SectionKey.From(bad!));
        }

        AssertJsonRoundTrip(SectionKey.Attachments, "attachments");
    }

    [Fact]
    public void Currency_iso_enforces_three_uppercase_ascii_letters_invariantly()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            CurrencyIso tryCode = CurrencyIso.From("  try ");
            Assert.Equal("TRY", tryCode.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal("USD", CurrencyIso.Usd.Value);
        Assert.Equal("SAR", CurrencyIso.Sar.Value);
        Assert.Equal("EGP", CurrencyIso.Egp.Value);
        Assert.Equal("EUR", CurrencyIso.Eur.Value);
        Assert.True(CurrencyIso.TryFrom("czk", out CurrencyIso czk));
        Assert.Equal("CZK", czk.Value);

        foreach (string? bad in new[] { null, "", "   ", "US", "USDD", "US1", "U$D" })
        {
            Assert.False(CurrencyIso.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => CurrencyIso.From(bad!));
        }

        AssertJsonRoundTrip(CurrencyIso.Sar, "SAR");
    }

    [Fact]
    public void Failure_code_matches_normalizer_constants_and_roundtrips_json()
    {
        Assert.Equal("DRIFT_SHAPE_CHANGED", FailureCode.DriftShapeChanged.Value);
        Assert.Equal("DRIFT_EXTRACTION_INFERENCE", FailureCode.DriftExtractionInference.Value);
        Assert.Equal("PARSE_UNRECOVERABLE_BUDGET", FailureCode.ParseUnrecoverableBudget.Value);
        Assert.Equal("PARSE_UNRECOVERABLE_PROPOSALS", FailureCode.ParseUnrecoverableProposalCount.Value);
        Assert.Equal("PARSE_UNRECOVERABLE_DURATION", FailureCode.ParseUnrecoverableDuration.Value);
        Assert.Equal("PARSE_UNRECOVERABLE_COMPLETION", FailureCode.ParseUnrecoverableCompletion.Value);
        Assert.Equal("PARSE_CONTRADICTORY_CURRENCY", FailureCode.ParseContradictoryCurrency.Value);
        Assert.Equal("PARSE_UNRECOGNIZED_CURRENCY", FailureCode.ParseUnrecognizedCurrency.Value);
        Assert.Equal("PARSE_AMBIGUOUS_CURRENCY_TOKEN", FailureCode.ParseAmbiguousCurrencyToken.Value);

        Assert.Equal(FailureCode.DriftShapeChanged, FailureCode.From("  drift_shape_changed "));
        Assert.True(FailureCode.TryFrom("custom-err_01", out FailureCode custom));
        Assert.Equal("CUSTOM-ERR_01", custom.Value);

        foreach (string? bad in new[] { null, "", "   ", "bad code", "err.1" })
        {
            Assert.False(FailureCode.TryFrom(bad, out _));
            Assert.Throws<ArgumentException>(() => FailureCode.From(bad!));
        }

        AssertJsonRoundTrip(FailureCode.ParseContradictoryCurrency, "PARSE_CONTRADICTORY_CURRENCY");
    }

    [Fact]
    public void Admin_page_key_validates_and_formats_routes()
    {
        Assert.Equal("/admin/overview", AdminPageKey.Overview.ToRoute());
        Assert.Equal("/admin/lifecycle", AdminPageKey.Lifecycle.ToRoute());
        Assert.Equal("/admin/economics", AdminPageKey.Economics.ToRoute());
        Assert.Equal("/admin/skills", AdminPageKey.Skills.ToRoute());
        Assert.Equal("/admin/clients", AdminPageKey.Clients.ToRoute());
        Assert.Equal("/admin/freelancers", AdminPageKey.Freelancers.ToRoute());
        Assert.Equal("/admin/timing", AdminPageKey.Timing.ToRoute());
        Assert.Equal("/admin/content", AdminPageKey.Content.ToRoute());
        Assert.Equal("/admin/scoring", AdminPageKey.Scoring.ToRoute());
        Assert.Equal("/admin/telemetry", AdminPageKey.Telemetry.ToRoute());
        Assert.Equal("/admin/settings", AdminPageKey.Settings.ToRoute());

        Assert.False(AdminPageKey.TryFrom("bad-route", out _));
        Assert.Throws<ArgumentException>(() => AdminPageKey.From("   "));

        AssertJsonRoundTrip(AdminPageKey.Telemetry, "telemetry");
    }

    [Fact]
    public void Budget_band_key_matches_budget_band_profile_keys()
    {
        Assert.Equal(
            BudgetBandProfile.Profiles.Select(static p => p.Key).ToArray(),
            BudgetBandKey.All.Select(static b => b.Value).ToArray());

        Assert.Equal(BudgetBandKey.Band100To499, BudgetBandKey.From(" 100_499 "));
        Assert.False(BudgetBandKey.TryFrom("100-499", out _));
        Assert.Throws<ArgumentException>(() => BudgetBandKey.From(""));

        AssertJsonRoundTrip(BudgetBandKey.Gte1000, "gte_1000");
    }

    [Fact]
    public void Json_serializer_supports_nullable_brands_dictionary_keys_and_rejects_invalid_tokens()
    {
        var map = new Dictionary<LabelKey, string>
        {
            [LabelKey.From("field.budget")] = "Budget",
        };
        string mapJson = JsonSerializer.Serialize(map);
        Assert.Equal("{\"field.budget\":\"Budget\"}", mapJson);
        Dictionary<LabelKey, string>? roundTrippedMap = JsonSerializer.Deserialize<Dictionary<LabelKey, string>>(mapJson);
        Assert.NotNull(roundTrippedMap);
        Assert.Equal("Budget", roundTrippedMap[LabelKey.From("field.budget")]);

        CurrencyIso? nullableCurrency = null;
        string nullJson = JsonSerializer.Serialize(nullableCurrency);
        Assert.Equal("null", nullJson);
        Assert.Null(JsonSerializer.Deserialize<CurrencyIso?>(nullJson));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CurrencyIso>("null"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CurrencyIso>("123"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CurrencyIso>("\"INVALID\""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FieldKey>("\"123-bad\""));
    }

    [Fact]
    public void Schema_column_ref_validates_non_blank_identifiers_and_formats_qualified_name()
    {
        var colRef = new SchemaColumnRef("  Projects ", " Executor_Name ");
        Assert.Equal("projects", colRef.Table);
        Assert.Equal("executor_name", colRef.Column);
        Assert.Equal("projects.executor_name", colRef.ToString());
        Assert.Equal(new SchemaColumnRef("projects", "executor_name"), colRef);

        Assert.True(SchemaColumnRef.TryCreate("owners", "hiring_rate_percent", out SchemaColumnRef ownerRef));
        Assert.Equal("owners.hiring_rate_percent", ownerRef.ToString());

        Assert.Throws<ArgumentException>(() => new SchemaColumnRef("", "col"));
        Assert.Throws<ArgumentException>(() => new SchemaColumnRef("tbl", "   "));
        Assert.Throws<ArgumentException>(() => new SchemaColumnRef("bad table", "col"));
        Assert.Throws<ArgumentException>(() => new SchemaColumnRef("tbl", "bad.col"));
        Assert.False(SchemaColumnRef.TryCreate("   ", "col", out _));
        Assert.False(SchemaColumnRef.TryCreate("tbl", "1bad", out _));
    }

    [Fact]
    public void Extraction_path_and_analytics_cohort_wire_helpers_handle_valid_and_invalid_inputs()
    {
        Assert.Equal("Structural", ExtractionPath.Structural.ToWireString());
        Assert.Equal("JsonLd", ExtractionPath.JsonLd.ToWireString());
        Assert.Equal("Inference", ExtractionPath.Inference.ToWireString());
        Assert.Equal("Projection", ExtractionPath.Projection.ToWireString());
        Assert.Equal("Unknown", ExtractionPath.Unknown.ToWireString());

        Assert.Equal(ExtractionPath.JsonLd, ExtractionPathExtensions.ParseOrUnknown("  jsonld "));
        Assert.Equal(ExtractionPath.Inference, ExtractionPathExtensions.ParseOrUnknown("INFERENCE"));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown(null));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown("garbage"));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown("999"));

        Assert.Equal("all", AnalyticsCohort.All.ToWireString());
        Assert.Equal("observed14", AnalyticsCohort.Observed14.ToWireString());
        Assert.Equal("observed21", AnalyticsCohort.Observed21.ToWireString());

        Assert.Equal(AnalyticsCohort.Observed14, AnalyticsCohortExtensions.ParseOrDefault("observed14"));
        Assert.Equal(AnalyticsCohort.Observed21, AnalyticsCohortExtensions.ParseOrDefault("  OBSERVED21 "));
        Assert.Equal(AnalyticsCohort.All, AnalyticsCohortExtensions.ParseOrDefault(null));
        Assert.Equal(AnalyticsCohort.Observed14, AnalyticsCohortExtensions.ParseOrDefault("999", AnalyticsCohort.Observed14));
    }
}
