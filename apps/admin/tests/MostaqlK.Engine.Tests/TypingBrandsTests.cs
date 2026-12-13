using System.Globalization;
using System.Text.Json;
using MostaqlK.Core.Business;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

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
        Assert.Equal("root", LanguageTag.Root.ToString());
        Assert.Equal("ar", LanguageTag.Arabic.ToString());
        Assert.Equal("en", LanguageTag.English.ToString());

        LanguageTag regional = LanguageTag.From(PlainString.From("  CS-CZ "));
        Assert.Equal("cs-cz", regional.ToString());
        Assert.Equal(LanguageTag.From(PlainString.From("cs")), regional.Parent);
        Assert.Equal(LanguageTag.Root, regional.Parent?.Parent);
        Assert.Null(LanguageTag.Root.Parent);

        Assert.Equal(
            [LanguageTag.From(PlainString.From("cs-cz")), LanguageTag.From(PlainString.From("cs")), LanguageTag.Root],
            regional.FallbackChain().ToArray());
        Assert.Equal([LanguageTag.Root], LanguageTag.Root.FallbackChain().ToArray());
        Assert.Empty(default(LanguageTag).FallbackChain().ToArray());

        Assert.True(LanguageTag.TryFrom(PlainString.From("zh-Hant-TW"), out LanguageTag zh));
        Assert.Equal("zh-hant-tw", zh.ToString());
        Assert.Equal(
            [LanguageTag.From(PlainString.From("zh-hant-tw")), LanguageTag.From(PlainString.From("zh-hant")), LanguageTag.From(PlainString.From("zh")), LanguageTag.Root],
            zh.FallbackChain().ToArray());

        foreach (string? bad in new[] { null, "", "   ", "a", "en_US", "ar--eg", "-ar", "ar-", "123" })
        {
            Assert.False(LanguageTag.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => LanguageTag.From(PlainString.From(bad!)));
        }

        AssertJsonRoundTrip(regional, "cs-cz");
    }

    [Fact]
    public void Label_key_validates_dot_delimited_lowercase_and_roundtrips_json()
    {
        LabelKey fieldKey = LabelKey.From(PlainString.From("  Field.Budget  "));
        LabelKey bandKey = LabelKey.From(PlainString.From("band.100_499"));
        LabelKey capKey = LabelKey.From(PlainString.From("cap.bidder_profiles.price_and_duration"));

        Assert.Equal("field.budget", fieldKey.ToString());
        Assert.Equal("band.100_499", bandKey.ToString());
        Assert.Equal("cap.bidder_profiles.price_and_duration", capKey.ToString());

        foreach (string? bad in new[] { null, "", "   ", ".field", "field.", "field..budget", "123.abc", "field budget" })
        {
            Assert.False(LabelKey.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => LabelKey.From(PlainString.From(bad!)));
        }

        AssertJsonRoundTrip(capKey, "cap.bidder_profiles.price_and_duration");
    }

    [Fact]
    public void Field_key_exposes_all_18_standard_fields_and_rejects_invalid_keys()
    {
        Assert.Equal(18, FieldKey.AllStandardFields.Count);
        Assert.Equal(18, FieldKey.AllStandardFields.Distinct().Count());
        Assert.Equal(FieldKey.Budget, FieldKey.From(PlainString.From("  BUDGET  ")));
        Assert.True(FieldKey.TryFrom(PlainString.From("proposal_count"), out FieldKey parsed));
        Assert.Equal(FieldKey.ProposalCount, parsed);

        foreach (string? bad in new[] { null, "", "   ", "1budget", "budget-key", "budget.key", "bad key" })
        {
            Assert.False(FieldKey.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => FieldKey.From(PlainString.From(bad!)));
        }

        AssertJsonRoundTrip(FieldKey.OngoingConversations, "ongoing_conversations");
    }

    [Fact]
    public void Section_key_exposes_all_6_standard_sections_and_roundtrips_json()
    {
        Assert.Equal(6, SectionKey.AllStandardSections.Count);
        Assert.Equal(6, SectionKey.AllStandardSections.Distinct().Count());
        Assert.Equal(SectionKey.Project, SectionKey.From(PlainString.From(" Project ")));
        Assert.True(SectionKey.TryFrom(PlainString.From("executor"), out SectionKey parsed));
        Assert.Equal(SectionKey.Executor, parsed);

        foreach (string? bad in new[] { null, "", "   ", "1section", "sec-tion", "sec.tion" })
        {
            Assert.False(SectionKey.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => SectionKey.From(PlainString.From(bad!)));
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
            CurrencyIso tryCode = CurrencyIso.From(PlainString.From("  try "));
            Assert.Equal("TRY", tryCode.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal("USD", CurrencyIso.Usd.ToString());
        Assert.Equal("SAR", CurrencyIso.Sar.ToString());
        Assert.Equal("EGP", CurrencyIso.Egp.ToString());
        Assert.Equal("EUR", CurrencyIso.Eur.ToString());
        Assert.True(CurrencyIso.TryFrom(PlainString.From("czk"), out CurrencyIso czk));
        Assert.Equal("CZK", czk.ToString());

        foreach (string? bad in new[] { null, "", "   ", "US", "USDD", "US1", "U$D" })
        {
            Assert.False(CurrencyIso.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => CurrencyIso.From(PlainString.From(bad!)));
        }

        AssertJsonRoundTrip(CurrencyIso.Sar, "SAR");
    }

    [Fact]
    public void Failure_code_matches_normalizer_constants_and_roundtrips_json()
    {
        Assert.Equal("DRIFT_SHAPE_CHANGED", FailureCode.DriftShapeChanged.ToString());
        Assert.Equal("DRIFT_EXTRACTION_INFERENCE", FailureCode.DriftExtractionInference.ToString());
        Assert.Equal("PARSE_UNRECOVERABLE_BUDGET", FailureCode.ParseUnrecoverableBudget.ToString());
        Assert.Equal("PARSE_UNRECOVERABLE_PROPOSALS", FailureCode.ParseUnrecoverableProposalCount.ToString());
        Assert.Equal("PARSE_UNRECOVERABLE_DURATION", FailureCode.ParseUnrecoverableDuration.ToString());
        Assert.Equal("PARSE_UNRECOVERABLE_COMPLETION", FailureCode.ParseUnrecoverableCompletion.ToString());
        Assert.Equal("PARSE_CONTRADICTORY_CURRENCY", FailureCode.ParseContradictoryCurrency.ToString());
        Assert.Equal("PARSE_UNRECOGNIZED_CURRENCY", FailureCode.ParseUnrecognizedCurrency.ToString());
        Assert.Equal("PARSE_AMBIGUOUS_CURRENCY_TOKEN", FailureCode.ParseAmbiguousCurrencyToken.ToString());

        Assert.Equal(FailureCode.DriftShapeChanged, FailureCode.From(PlainString.From("  drift_shape_changed ")));
        Assert.True(FailureCode.TryFrom(PlainString.From("custom-err_01"), out FailureCode custom));
        Assert.Equal("CUSTOM-ERR_01", custom.ToString());

        foreach (string? bad in new[] { null, "", "   ", "bad code", "err.1" })
        {
            Assert.False(FailureCode.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => FailureCode.From(PlainString.From(bad!)));
        }

        AssertJsonRoundTrip(FailureCode.ParseContradictoryCurrency, "PARSE_CONTRADICTORY_CURRENCY");
    }

    [Fact]
    public void Admin_page_key_validates_and_formats_routes()
    {
        Assert.Equal("/admin/overview", AdminPageKey.Overview.ToRoute().Value);
        Assert.Equal("/admin/lifecycle", AdminPageKey.Lifecycle.ToRoute().Value);
        Assert.Equal("/admin/economics", AdminPageKey.Economics.ToRoute().Value);
        Assert.Equal("/admin/skills", AdminPageKey.Skills.ToRoute().Value);
        Assert.Equal("/admin/clients", AdminPageKey.Clients.ToRoute().Value);
        Assert.Equal("/admin/freelancers", AdminPageKey.Freelancers.ToRoute().Value);
        Assert.Equal("/admin/timing", AdminPageKey.Timing.ToRoute().Value);
        Assert.Equal("/admin/content", AdminPageKey.Content.ToRoute().Value);
        Assert.Equal("/admin/scoring", AdminPageKey.Scoring.ToRoute().Value);
        Assert.Equal("/admin/telemetry", AdminPageKey.Telemetry.ToRoute().Value);
        Assert.Equal("/admin/settings", AdminPageKey.Settings.ToRoute().Value);

        Assert.False(AdminPageKey.TryFrom(PlainString.From("bad-route"), out _));
        Assert.Throws<ArgumentException>(() => AdminPageKey.From(PlainString.From("   ")));

        AssertJsonRoundTrip(AdminPageKey.Telemetry, "telemetry");
    }

    [Fact]
    public void Budget_band_key_matches_budget_band_profile_keys()
    {
        Assert.Equal(
            BudgetBandProfile.Profiles.Select(static p => p.BandKey).ToArray(),
            BudgetBandKey.All.ToArray());

        Assert.Equal(BudgetBandKey.Band100To499, BudgetBandKey.From(PlainString.From(" 100_499 ")));
        Assert.False(BudgetBandKey.TryFrom(PlainString.From("100-499"), out _));
        Assert.Throws<ArgumentException>(() => BudgetBandKey.From(PlainString.From("")));

        AssertJsonRoundTrip(BudgetBandKey.Gte1000, "gte_1000");
    }

    [Fact]
    public void Json_serializer_supports_nullable_brands_dictionary_keys_and_rejects_invalid_tokens()
    {
        var map = new Dictionary<LabelKey, string>
        {
            [LabelKey.From(PlainString.From("field.budget"))] = "Budget",
        };
        string mapJson = JsonSerializer.Serialize(map);
        Assert.Equal("{\"field.budget\":\"Budget\"}", mapJson);
        Dictionary<LabelKey, string>? roundTrippedMap = JsonSerializer.Deserialize<Dictionary<LabelKey, string>>(mapJson);
        Assert.NotNull(roundTrippedMap);
        Assert.Equal("Budget", roundTrippedMap[LabelKey.From(PlainString.From("field.budget"))]);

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
        var colRef = new SchemaColumnRef(
            TableName.From(PlainString.From("  Projects ")),
            ColumnName.From(PlainString.From(" Executor_Name ")));
        Assert.Equal("projects", colRef.Table.ToString());
        Assert.Equal("executor_name", colRef.Column.ToString());
        Assert.Equal("projects.executor_name", colRef.ToString());
        Assert.Equal(
            new SchemaColumnRef(TableName.From(PlainString.From("projects")), ColumnName.From(PlainString.From("executor_name"))),
            colRef);

        Assert.True(TableName.TryFrom(PlainString.From("owners"), out TableName ownersTable));
        Assert.True(ColumnName.TryFrom(PlainString.From("hiring_rate_percent"), out ColumnName hiringCol));
        var ownerRef = new SchemaColumnRef(ownersTable, hiringCol);
        Assert.Equal("owners.hiring_rate_percent", ownerRef.ToString());

        Assert.Throws<ArgumentException>(() => TableName.From(PlainString.From("")));
        Assert.Throws<ArgumentException>(() => ColumnName.From(PlainString.From("   ")));
        Assert.Throws<ArgumentException>(() => TableName.From(PlainString.From("bad table")));
        Assert.Throws<ArgumentException>(() => ColumnName.From(PlainString.From("bad.col")));
        Assert.False(TableName.TryFrom(PlainString.From("   "), out _));
        Assert.False(ColumnName.TryFrom(PlainString.From("1bad"), out _));

        SecretCookie cookie = SecretCookie.From(PlainString.From("session=secret123"));
        AuthToken token = AuthToken.From(PlainString.From("bearer-secret"));
        Assert.Equal("[REDACTED]", cookie.ToString());
        Assert.Equal("[REDACTED]", token.ToString());
        Assert.Equal("session=secret123", cookie.ExposeSecretForBoundary().Value);
        Assert.Equal("bearer-secret", token.ExposeTokenForBoundary().Value);
    }

    [Fact]
    public void Extraction_path_and_analytics_cohort_wire_helpers_handle_valid_and_invalid_inputs()
    {
        Assert.Equal("Structural", ExtractionPath.Structural.ToWire().Value);
        Assert.Equal("JsonLd", ExtractionPath.JsonLd.ToWire().Value);
        Assert.Equal("Inference", ExtractionPath.Inference.ToWire().Value);
        Assert.Equal("Projection", ExtractionPath.Projection.ToWire().Value);
        Assert.Equal("Unknown", ExtractionPath.Unknown.ToWire().Value);

        Assert.Equal(ExtractionPath.JsonLd, ExtractionPathExtensions.ParseOrUnknown(PlainString.From("  jsonld ")));
        Assert.Equal(ExtractionPath.Inference, ExtractionPathExtensions.ParseOrUnknown(PlainString.From("INFERENCE")));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown(PlainString.From(null)));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown(PlainString.From("garbage")));
        Assert.Equal(ExtractionPath.Unknown, ExtractionPathExtensions.ParseOrUnknown(PlainString.From("999")));

        Assert.Equal("all", AnalyticsCohort.All.ToWire().Value);
        Assert.Equal("observed14", AnalyticsCohort.Observed14.ToWire().Value);
        Assert.Equal("observed21", AnalyticsCohort.Observed21.ToWire().Value);

        Assert.Equal(AnalyticsCohort.Observed14, AnalyticsCohortExtensions.ParseOrDefault(PlainString.From("observed14")));
        Assert.Equal(AnalyticsCohort.Observed21, AnalyticsCohortExtensions.ParseOrDefault(PlainString.From("  OBSERVED21 ")));
        Assert.Equal(AnalyticsCohort.All, AnalyticsCohortExtensions.ParseOrDefault(PlainString.From(null)));
        Assert.Equal(AnalyticsCohort.Observed14, AnalyticsCohortExtensions.ParseOrDefault(PlainString.From("999"), AnalyticsCohort.Observed14));
    }

    [Fact]
    public void Wave0_operational_web_brands_and_closed_enums_validate_and_roundtrip_json()
    {
        Assert.Equal(AssetId.From(PlainLong.From(10L)), JsonSerializer.Deserialize<AssetId>("10"));
        Assert.Throws<ArgumentOutOfRangeException>(() => AssetId.From(PlainLong.From(0L)));
        Assert.Equal(WorkItemId.From(PlainLong.From(99L)), JsonSerializer.Deserialize<WorkItemId>("99"));
        Assert.Equal(SnapshotId.From(PlainLong.From(3L)), JsonSerializer.Deserialize<SnapshotId>("3"));

        AssertJsonRoundTrip(SecretKey.From(PlainString.From(" Mostaql.Cookie ")), "mostaql.cookie");
        AssertJsonRoundTrip(SchemaModuleId.From(PlainString.From(" Core ")), "core");
        AssertJsonRoundTrip(OperationId.From(PlainString.From("op-123")), "op-123");
        AssertJsonRoundTrip(FencingToken.From(PlainString.From("tok-1")), "tok-1");
        AssertJsonRoundTrip(ProfileCanonKey.From(PlainString.From("Headline")), "headline");
        string hex64 = new('a', 64);
        AssertJsonRoundTrip(Sha256Hex.From(PlainString.From(hex64.ToUpperInvariant())), hex64);
        Assert.False(Sha256Hex.TryFrom(PlainString.From("short"), out _));

        AssertJsonRoundTrip(HttpUrl.From(PlainString.From(UrlFixtureGenerator.MostaqlProjectsUrl)), UrlFixtureGenerator.MostaqlProjectsUrl);
        Assert.False(HttpUrl.TryFrom(PlainString.From("ftp://mostaql.com"), out _));
        Assert.Equal(HttpStatusCodeValue.From(PlainInt.From(429)), JsonSerializer.Deserialize<HttpStatusCodeValue>("429"));
        Assert.False(HttpStatusCodeValue.TryFrom(PlainInt.From(99), out _));
        Assert.Equal(ByteSize.From(PlainLong.From(2048L)), JsonSerializer.Deserialize<ByteSize>("2048"));
        Assert.Equal(RatingScore.From(PlainDouble.From(4.8d)), JsonSerializer.Deserialize<RatingScore>("4.8"));
        Assert.False(RatingScore.TryFrom(PlainDouble.From(5.1d), out _));

        AssertJsonRoundTrip(FileExtension.From(PlainString.From(".PDF")), "pdf");
        AssertJsonRoundTrip(HexColor.From(PlainString.From("#14B8A6")), "#14B8A6");
        AssertJsonRoundTrip(DomainName.From(PlainString.From("Mostaql.com")), "mostaql.com");
        AssertJsonRoundTrip(FilterKey.BudgetBand, "budget_band");
        Assert.Equal(16, FilterKey.All.Count);
        Assert.False(FilterKey.TryFrom(PlainString.From("unknown_filter"), out _));
        AssertJsonRoundTrip(AppRoutePath.From(PlainString.From("//MainWindowPage")), "//MainWindowPage");

        Assert.Equal(1, WorkLane.Discovery.ToLaneNumber().Value);
        Assert.Equal(WorkLane.Warm, WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(2))));
        AssertJsonRoundTrip(WorkLane.Cold, "cold");
        AssertJsonRoundTrip(ExportFormat.Parquet, "parquet");
        AssertJsonRoundTrip(AuthMode.Authenticated, "authenticated");
        AssertJsonRoundTrip(EnvelopeStatus.Unavailable, "unavailable");
        AssertJsonRoundTrip(MetricStatus.Insufficient, "insufficient");
        AssertJsonRoundTrip(JobRunStatus.Completed, "completed");
        AssertJsonRoundTrip(MaintenanceOperation.Rollups, "rollups");
        AssertJsonRoundTrip(ProfileReadErrorKind.SessionExpired, "session_expired");
        AssertJsonRoundTrip(FailureDisposition.Terminal, "terminal");
        Assert.True(FailureDisposition.Terminal.IsTerminal().Value);
    }

    /// <summary>
    /// The scraped-detail brands are the type-level half of the Enriched contract: a capture
    /// that is not site vocabulary (a bare float latched as a status, an over-long blob) cannot
    /// be constructed, so it can never reach storage as a contractual field.
    /// </summary>
    [Fact]
    public void Scraped_detail_brands_reject_shape_invalid_captures_and_roundtrip_json()
    {
        // The incident shape: a numeric mis-latch is not a status/type/cadence/name.
        foreach (string? bad in new[] { null, "", "   ", "1370.047", "123", "!!!" })
        {
            Assert.False(ProjectStatusText.TryFrom(PlainString.From(bad), out _));
            Assert.False(ProjectTypeText.TryFrom(PlainString.From(bad), out _));
            Assert.False(RenewalPeriodText.TryFrom(PlainString.From(bad), out _));
            Assert.False(PersonName.TryFrom(PlainString.From(bad), out _));
            Assert.Throws<ArgumentException>(() => ProjectStatusText.From(PlainString.From(bad!)));
        }

        // Label brands accept real site vocabulary, including Arabic (the wire form escapes
        // non-ASCII, so assert value round-trip rather than the literal wire string).
        var arabicStatus = ProjectStatusText.From(PlainString.From("مفتوح"));
        Assert.Equal(arabicStatus, JsonSerializer.Deserialize<ProjectStatusText>(JsonSerializer.Serialize(arabicStatus)));
        Assert.Equal("مفتوح", arabicStatus.ToString());
        var arabicType = ProjectTypeText.From(PlainString.From("عقد متجدد"));
        Assert.Equal("عقد متجدد", arabicType.ToString());
        Assert.Equal("3 أشهر", RenewalPeriodText.From(PlainString.From("3 أشهر")).ToString());
        Assert.Equal("Yo G.", PersonName.From(PlainString.From("Yo G.")).ToString());

        // Text brands are shape-only: digits and punctuation are legitimate budget/meta content.
        AssertJsonRoundTrip(BudgetText.From(PlainString.From("$100.00 - $250.00")), "$100.00 - $250.00");
        AssertJsonRoundTrip(BudgetText.From(PlainString.From("1370.047")), "1370.047");
        Assert.Equal("مصر", ClientMetaText.From(PlainString.From("مصر")).ToString());
        Assert.False(BudgetText.TryFrom(PlainString.From(new string('x', 121)), out _));
        Assert.False(ProjectStatusText.TryFrom(PlainString.From(new string('x', 61)), out _));

        // Whitespace is trimmed at creation, like every other scraped-text brand.
        Assert.Equal("Open", ProjectStatusText.From(PlainString.From("  Open  ")).ToString());
        Assert.Equal("Open", ProjectStatusText.From(PlainString.From("Open")).Primitive.Value);
    }

    /// <summary>
    /// The canonical-URL brands are the type-level half of the URL contract: both sites
    /// address projects as <c>/project/{id}-{slug}</c>, so a slugless or mistyped address
    /// cannot be constructed — the incident row <c>mostaql.com/project/900002</c> is exactly
    /// the shape these brands refuse.
    /// </summary>
    [Fact]
    public void Canonical_project_url_and_slug_brands_reject_non_canonical_shapes()
    {
        // Slug charset: percent-encoded UTF-8, raw Unicode letters, ASCII unreserved marks.
        Assert.True(UrlSlug.TryFrom(PlainString.From("%D8%AA%D9%88%D8%B2%D9%8A%D8%B9-%D8%A7%D9%86%D8%A7%D8%B1%D8%A9"), out var encoded));
        Assert.True(UrlSlug.TryFrom(PlainString.From("توزيع-انارة"), out _));
        Assert.True(UrlSlug.TryFrom(PlainString.From("Network-Lab_2024.v2~x"), out _));
        foreach (string? bad in new[] { null, "", "   ", "---", "%ZZ", "%2", "a/b", "a?b", "a b", "a#b" })
        {
            Assert.False(UrlSlug.TryFrom(PlainString.From(bad), out _), $"slug should reject '{bad}'");
        }

        // Canonical shape: /project/{digits}-{slug}; slugless, non-numeric id, and
        // off-path addresses all fail.
        Assert.True(CanonicalProjectUrl.TryFrom(
            PlainString.From(UrlFixtureGenerator.MostaqlCanonicalProjectUrl(1298644, "%D8%AA%D9%88%D8%B2%D9%8A%D8%B9")), out _));
        Assert.True(CanonicalProjectUrl.TryFrom(
            PlainString.From(UrlFixtureGenerator.NafezlyCanonicalProjectUrl(56540, "Network-Lab", "?bid=1")), out _));
        Assert.True(CanonicalProjectUrl.TryFrom(
            PlainString.From(UrlFixtureGenerator.MostaqlCanonicalProjectUrlTrailingSlash(1298644, "slug")), out _));
        foreach (string? bad in new[]
        {
            null, "",
            "https://mostaql.com/project/900002",                    // the incident: slugless
            "https://mostaql.com/project/",                          // empty id+slug
            "https://mostaql.com/project/-slug",                     // empty id
            "https://mostaql.com/project/1-",                        // empty slug
            "https://mostaql.com/project/1a-slug",                   // non-numeric id
            "https://mostaql.com/projects/900001",                   // plural path
            "https://mostaql.com/x/project/1-slug",                  // not root project path
            "ftp://mostaql.com/project/1-slug",                      // non-http scheme
            "not a url",
        })
        {
            Assert.False(CanonicalProjectUrl.TryFrom(PlainString.From(bad), out _), $"url should reject '{bad}'");
        }

        // FromParts is the single construction point for canonical addresses.
        var slug = UrlSlug.From(PlainString.From("my-project"));
        var built = CanonicalProjectUrl.FromParts(
            PlainString.From(UrlFixtureGenerator.MostaqlBaseUrl),
            SiteProjectId.From(PlainLong.From(42)),
            slug);
        Assert.Equal(UrlFixtureGenerator.MostaqlCanonicalProjectUrl(42, "my-project"), built.ToString());
        Assert.Throws<ArgumentException>(() => CanonicalProjectUrl.From(PlainString.From("https://mostaql.com/project/42")));

        AssertJsonRoundTrip(UrlSlug.From(PlainString.From("my-project")), "my-project");
        string canonical = UrlFixtureGenerator.MostaqlCanonicalProjectUrl(42, "my-project");
        AssertJsonRoundTrip(CanonicalProjectUrl.From(PlainString.From(canonical)), canonical);
    }
}
