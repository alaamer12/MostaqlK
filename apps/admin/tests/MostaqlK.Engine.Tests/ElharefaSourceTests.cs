using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Elharefa JSON-API contract tests: the paginated <c>/jobs</c> envelope, the
/// verified enum code maps recovered from the site's Angular bundle, Arabic
/// permalink escaping, and the browser-fallback seam (primary failure → one
/// browser-grade retry → honest error when both fail).
/// </summary>
public sealed class ElharefaSourceTests
{
    private const string JobId = "60a4d940b060420a84606cefec2ca6ff";
    private const string ApiRoot = "https://api.elharefa.com";
    private const string LoopbackApi = "http://localhost:9999/api";

    private static string JobJson() => $$"""
        {
          "id": "{{JobId}}",
          "ownerId": "93374bdf1ade43dcbbaf4abf58ea6f6f",
          "title": "Monthly part-time digital marketer",
          "details": "<p>Need a marketer</p>",
          "category": 4,
          "experience": 3,
          "commitment": 1,
          "jobType": 3,
          "duration": 3,
          "deadline": "2027-03-02T00:00:00",
          "budgetFrom": 8000,
          "budgetTo": 12000,
          "currency": 1,
          "status": 2,
          "totalProposals": 8,
          "permaLink": "Monthly-Part-Time-Marketer-60a4d940b0",
          "commission": 10,
          "tax": 5,
          "created": "2026-12-24T21:21:00.4706714",
          "lastModified": "2026-12-25T10:00:00",
          "totalRating": 4.5,
          "totalReviews": 12,
          "jobSkills": [ { "id": "s1", "name": "SEO", "order": 1 } ],
          "attachments": [ { "id": "a1", "name": "brief.pdf", "url": "https://files.elharefa.com/brief.pdf", "size": 1024 } ]
        }
        """;

    // ---------- DTO / JSON boundary ----------

    [Fact]
    public void ParseJobList_ReadsEnvelopeAndFullItems()
    {
        var json = $$"""
            {"items":[{{JobJson()}}],"index":0,"size":24,"totalItems":1,"totalPages":1}
            """;

        var envelope = ElharefaJson.ParseJobList(json);

        Assert.NotNull(envelope);
        var items = Assert.IsType<List<ElharefaJob>>(envelope.Items);
        Assert.Single(items);
        Assert.Equal(1, envelope.TotalPages);
        Assert.Equal(JobId, items[0].Id);
        Assert.Equal(8000m, items[0].BudgetFrom);
    }

    [Fact]
    public void ParseJobList_ReturnsNull_OnMalformedJson()
    {
        Assert.Null(ElharefaJson.ParseJobList("{not json"));
        Assert.Null(ElharefaJson.ParseJob("[1,2,3]"));
    }

    // ---------- Verified enum maps ----------

    [Theory]
    [InlineData(1, "Immediately")]
    [InlineData(3, "1 - 3 months")]
    [InlineData(5, "More than 6 months")]
    public void DurationLabel_MapsVerifiedCodes(int code, string expected) =>
        Assert.Equal(expected, ElharefaJson.Codes.DurationLabel(code));

    [Theory]
    [InlineData(1, "Freelance")]
    [InlineData(3, "Full Time - Work From Home")]
    public void CommitmentLabel_MapsVerifiedCodes(int code, string expected) =>
        Assert.Equal(expected, ElharefaJson.Codes.CommitmentLabel(code));

    [Theory]
    [InlineData(2, "One-Time Project")]
    [InlineData(3, "Monthly Project")]
    public void JobTypeLabel_MapsVerifiedCodes(int code, string expected) =>
        Assert.Equal(expected, ElharefaJson.Codes.JobTypeLabel(code));

    [Theory]
    [InlineData(1, "EGP")]
    [InlineData(2, "USD")]
    [InlineData(4, "AED")]
    public void CurrencyLabel_MapsVerifiedCodes(int code, string expected) =>
        Assert.Equal(expected, ElharefaJson.Codes.CurrencyLabel(code));

    [Fact]
    public void Codes_ReturnNull_ForUnknownCodes()
    {
        Assert.Null(ElharefaJson.Codes.DurationLabel(99));
        Assert.Null(ElharefaJson.Codes.JobTypeLabel(0));
        Assert.Null(ElharefaJson.Codes.CurrencyLabel(7));
        Assert.Null(ElharefaJson.Codes.DurationLabel(null));
    }

    [Fact]
    public void BudgetText_AppendsCurrencyLabel()
    {
        var job = ElharefaJson.ParseJob(JobJson())!;
        Assert.Equal("8000 - 12000 EGP", ElharefaJson.BudgetText(job));
    }

    [Fact]
    public void BuildAttributes_EmitsRawCodesAndLabels()
    {
        var job = ElharefaJson.ParseJob(JobJson())!;
        var attributes = ElharefaJson.BuildAttributes(job, "slug");

        Assert.Contains(attributes, a => HasAttr(a, "duration", "3"));
        Assert.Contains(attributes, a => HasAttr(a, "duration_label", "1 - 3 months"));
        Assert.Contains(attributes, a => HasAttr(a, "job_type_label", "Monthly Project"));
        Assert.Contains(attributes, a => HasAttr(a, "currency_label", "EGP"));
    }

    // ---------- URL building ----------

    [Fact]
    public void BuildApiDetailUrl_EscapesArabicAndSpacedPermalinks()
    {
        var url = ElharefaSource.Instance.BuildApiDetailUrl(
            PlainString.From("وظيفة تسويق رقمي 60a4d940b0")).ToString();

        Assert.StartsWith(ApiRoot + "/jobs/find-by-permalink/", url);
        Assert.DoesNotContain(" ", url);
        Assert.Contains("%", url);
        // Round-trip: the escaped segment decodes back to the original slug.
        var segment = url[(url.LastIndexOf('/') + 1)..];
        Assert.Equal("وظيفة تسويق رقمي 60a4d940b0", Uri.UnescapeDataString(segment));
    }

    [Fact]
    public void BuildApiListUrl_FormatsPagination()
    {
        Assert.Equal(
            ApiRoot + "/jobs?Index=2&Size=24",
            ElharefaSource.Instance.BuildApiListUrl(
                NonNegativeInt.From(PlainInt.From(2)),
                PositiveInt.From(PlainInt.From(24))).ToString());
    }

    [Fact]
    public void ApiBase_UsesEnvOverride_WhenAbsoluteHttpUrl()
    {
        ProcessEnvironment.OverrideReaderForTests(name =>
            string.Equals(name, "MOSTAQLK_ELHAREFA_API_BASE_URL", StringComparison.Ordinal) ? LoopbackApi : null);
        try
        {
            var source = new ElharefaSource();
            Assert.Equal(LoopbackApi, source.ApiBase.ToString());
            Assert.Equal(
                LoopbackApi + "/jobs?Index=0&Size=24",
                source.BuildApiListUrl(
                    NonNegativeInt.From(PlainInt.From(0)),
                    PositiveInt.From(PlainInt.From(24))).ToString());
        }
        finally
        {
            ProcessEnvironment.OverrideReaderForTests(null);
        }
    }

    [Fact]
    public void ApiBase_FallsBackToCanonical_OnInvalidOverride()
    {
        ProcessEnvironment.OverrideReaderForTests(name =>
            string.Equals(name, "MOSTAQLK_ELHAREFA_API_BASE_URL", StringComparison.Ordinal) ? "not a url" : null);
        try
        {
            Assert.Equal(ApiRoot, new ElharefaSource().ApiBase.ToString());
        }
        finally
        {
            ProcessEnvironment.OverrideReaderForTests(null);
        }
    }

    // ---------- Discovery over the paginated API ----------

    [Fact]
    public async Task Discovery_ReadsPaginatedJobs_WithoutPerJobCalls()
    {
        var listJson = $$"""
            {"items":[{{JobJson()}}],"index":0,"size":24,"totalItems":1,"totalPages":1}
            """;
        var wire = new QueueHandler([Ok(listJson)]);
        var discovery = new ElharefaDiscovery(CreateFetcher(wire));

        var result = await discovery.DiscoverAsync(null, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        var summary = Assert.Single(result.Value);
        Assert.Equal("Monthly part-time digital marketer", summary.Title.Primitive.Value);
        Assert.Equal(8, summary.ProposalCount.Primitive.Value);
        Assert.Equal(1, wire.Count); // exactly one API call — items carry full detail
    }

    [Fact]
    public async Task Discovery_FallsBackToBrowser_WhenPrimaryFails()
    {
        var wire = new QueueHandler([new HttpResponseMessage(HttpStatusCode.InternalServerError)]);
        var listJson = $$"""
            {"items":[{{JobJson()}}],"index":0,"size":24,"totalItems":1,"totalPages":1}
            """;
        var fallback = new ScriptedBrowserFallback(PlainString.From(listJson));
        var discovery = new ElharefaDiscovery(CreateFetcher(wire), fallback);

        var result = await discovery.DiscoverAsync(null, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Single(result.Value);
        Assert.Equal(1, fallback.Calls);
        Assert.True(wire.Count >= 1); // primary path attempted (pipeline may retry transients)
    }

    [Fact]
    public async Task Discovery_ReturnsPrimaryError_WhenBothPathsFail()
    {
        var wire = new QueueHandler([new HttpResponseMessage(HttpStatusCode.InternalServerError)]);
        var discovery = new ElharefaDiscovery(
            CreateFetcher(wire),
            NullElharefaBrowserFallback.Instance);

        var result = await discovery.DiscoverAsync(null, CancellationToken.None);

        Assert.True(result.IsError.Value);
    }

    // ---------- Enrichment + fallback ----------

    [Fact]
    public async Task Enrichment_MapsFullDetails_AndSatisfiesEnrichedContract()
    {
        var wire = new QueueHandler([Ok(JobJson())]);
        var enrichment = new ElharefaEnrichment(CreateFetcher(wire));
        var projectId = ProjectIdFor(JobId);

        var result = await enrichment.EnrichAsync(projectId, CancellationToken.None);

        Assert.True(result.IsOk.Value);
        var details = result.Value;
        Assert.Equal(EnrichmentStatus.Enriched, details.EnrichmentStatus);
        // ADR-0023: client profiles are auth-gated — identity is honestly
        // withheld (display label rendered at the UI layer), never fabricated.
        Assert.True(details.Owner.Name.IsNullOrWhiteSpace);
        Assert.Equal(ClientIdentityState.AuthGated, details.ClientIdentityState);
        Assert.NotNull(details.EnrichedAt);
        // No synthetic deadline-created arithmetic: the duration enum is an
        // engagement bucket, and jobType=3 is a monthly recurring contract.
        Assert.Null(details.DeliveryDays);
        Assert.Equal(DurationShapeKind.Recurring, details.DurationShape);
        Assert.Equal(BudgetShapeKind.Range, details.BudgetShape);
        Assert.Equal(CurrencyIso.Egp, details.BudgetCurrency);
        Assert.Equal(8000m, details.BudgetMin.GetValueOrDefault().Value);
        Assert.Equal(12000m, details.BudgetMax.GetValueOrDefault().Value);
        Assert.NotNull(details.Budget);
        Assert.NotNull(details.ProjectStatus);
        Assert.Equal("Monthly", details.RenewalPeriod?.Primitive.Value);
        Assert.Contains(details.Attributes, a => HasAttr(a, "duration_label", "1 - 3 months"));
        Assert.Contains(details.Owner.Attributes, a => HasAttr(a, "total_reviews", "12"));
    }

    [Fact]
    public async Task Enrichment_UsesBrowserFallback_AfterPrimaryFailure()
    {
        var wire = new QueueHandler([new HttpResponseMessage(HttpStatusCode.InternalServerError)]);
        var fallback = new ScriptedBrowserFallback(PlainString.From(JobJson()));
        var enrichment = new ElharefaEnrichment(CreateFetcher(wire), fallback);

        var result = await enrichment.EnrichAsync(ProjectIdFor(JobId), CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal(EnrichmentStatus.Enriched, result.Value.EnrichmentStatus);
        Assert.Equal(1, fallback.Calls);
        Assert.True(wire.Count >= 1);
    }

    [Fact]
    public async Task Enrichment_FailsHonestly_WhenPrimaryAndFallbackFail()
    {
        var wire = new QueueHandler([new HttpResponseMessage(HttpStatusCode.InternalServerError)]);
        var enrichment = new ElharefaEnrichment(
            CreateFetcher(wire),
            NullElharefaBrowserFallback.Instance);

        var result = await enrichment.EnrichAsync(ProjectIdFor(JobId), CancellationToken.None);

        Assert.True(result.IsError.Value);
    }

    // ---------- ADR-0023: 13-job unset-budget regression ----------
    //
    // Live-captured shape of the 13 Elharefa jobs that previously degraded to
    // 'Failed' because the API's budgetFrom=budgetTo=0 sentinel met the rigid
    // v14 contract. Each case replays a distinct payload variant (ASCII and
    // Arabic permalinks, all jobType/duration codes, deadline present and
    // absent) and asserts the honest 'unset' shape ingests as Enriched.

    public static IEnumerable<object?[]> UnsetBudgetJobs => new object?[][]
    {
        new object?[] { "60a4d940b060420a84606cefec2ca6aa", "Data Analysis Freelance", "Data-Analysis-Freelance-60a4d940b0", 1, 2, "2027-03-02T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6ab", "Digital Forensics Part-Time", "Digital-Forensics-8471019dba", 1, 1, "2027-01-15T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6ac", "Sales Data Analysis Electronics", "Sales-Data-Analysis-72dbd406f1", 1, 3, "2027-02-01T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6ad", "Data Analyst Freelance", "Data-Analyst-Freelance-1ed4f32838", 1, 4, (string?)null },
        new object?[] { "60a4d940b060420a84606cefec2ca6ae", "Klick Logo Design", "Modern-Minimalist-Logo-ff4c3e0357", 2, 2, "2027-04-10T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6af", "RTL Brand Identity", "تصميم-هوية-بصرية-318a740e05", 2, 5, (string?)null },
        new object?[] { "60a4d940b060420a84606cefec2ca6b0", "Arabic Landing Page", "صفحة-هبوط-عربية-8f4877b281", 2, 3, "2027-05-20T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6b1", "Mobile App UI Kit", "ui-kit-تطبيق-9d1e710bfd", 2, 1, "2027-02-28T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6b2", "SEO Content Writer", "seo-writer-c991f58f2e", 3, 2, "2027-06-01T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6b3", "Monthly Social Media", "social-monthly-e68364b9de", 3, 3, (string?)null },
        new object?[] { "60a4d940b060420a84606cefec2ca6b4", "Part-Time Accountant", "accountant-a0ec2fc7db", 3, 4, "2027-03-30T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6b5", "Weekly DevOps Support", "devops-weekly-efcc5e8e51", 3, 5, "2027-07-01T00:00:00" },
        new object?[] { "60a4d940b060420a84606cefec2ca6b6", "E-commerce Photo Editing", "photo-editing-582b1d38aa", 1, 2, "2027-01-31T00:00:00" },
    };

    [Theory]
    [MemberData(nameof(UnsetBudgetJobs))]
    public async Task Enrichment_UnsetBudgetSentinel_EnrichesWithHonestShapes(
        string jobId, string title, string permaLink, int jobType, int duration, string? deadline)
    {
        var deadlineJson = deadline is null ? "" : $"\"deadline\": \"{deadline}\",";
        var json = $$"""
            {
              "id": "{{jobId}}",
              "ownerId": "93374bdf1ade43dcbbaf4abf58ea6f6f",
              "title": "{{title}}",
              "details": "<p>Scope</p>",
              "category": 4,
              "experience": 2,
              "commitment": 1,
              "jobType": {{jobType}},
              "duration": {{duration}},
              {{deadlineJson}}
              "budgetFrom": 0,
              "budgetTo": 0,
              "currency": 1,
              "status": 2,
              "totalProposals": 3,
              "permaLink": "{{permaLink}}",
              "created": "2026-12-20T10:00:00",
              "jobSkills": [ { "id": "s1", "name": "Writing", "order": 1 } ]
            }
            """;
        var wire = new QueueHandler([Ok(json)]);
        var enrichment = new ElharefaEnrichment(CreateFetcher(wire));

        var result = await enrichment.EnrichAsync(ProjectIdFor(jobId), CancellationToken.None);

        Assert.False(result.IsError.Value, $"job {jobId} failed enrichment");
        var details = result.Value;
        Assert.Equal(EnrichmentStatus.Enriched, details.EnrichmentStatus);
        Assert.Equal(BudgetShapeKind.Unset, details.BudgetShape);
        Assert.Null(details.Budget);
        Assert.Null(details.BudgetMin);
        Assert.Null(details.BudgetMax);
        // ADR-0023: an 'unset' budget carries no currency either — the Silver
        // bounds trigger rejects currency under a non-numeric shape.
        Assert.Null(details.BudgetCurrency);
        Assert.True(details.Owner.Name.IsNullOrWhiteSpace);
        Assert.Equal(ClientIdentityState.AuthGated, details.ClientIdentityState);
        Assert.Null(details.DeliveryDays);
        Assert.True(details.DurationShape is DurationShapeKind.Bucket
            or DurationShapeKind.Recurring or DurationShapeKind.Unset,
            $"unexpected duration shape {details.DurationShape}");
        Assert.NotNull(details.ProjectStatus);
        Assert.NotNull(details.EnrichedAt);
    }

    // ---------- Helpers ----------

    private static bool HasAttr(ScrapedAttributeValue attribute, string key, string value) =>
        string.Equals(attribute.Key.Primitive.Value, key, StringComparison.Ordinal)
        && string.Equals(attribute.RawValue?.Value, value, StringComparison.Ordinal);

    private static SourceProjectId ProjectIdFor(string jobId)
    {
        Assert.True(ElharefaSource.TrySiteProjectIdFromJobId(PlainString.From(jobId), out var siteId));
        return new SourceProjectId(ElharefaSource.Instance.Id, siteId);
    }

    private static ElharefaFetcher CreateFetcher(QueueHandler wire)
    {
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, null, _ => wire);
        var pipeline = new SourceTransportPipeline(
            registry, UnavailableCffiHttpEngine.Instance, new NullPolicyFactory());
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        var jars = new CookieJarProvider([ElharefaSource.Instance]);

        return new ElharefaFetcher(new NullPolicyFactory(), jars, readiness, pipeline);
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    /// <summary>Scripted browser fallback: returns a canned body, counts invocations.</summary>
    private sealed class ScriptedBrowserFallback : IElharefaBrowserFallback
    {
        private readonly PlainString _body;

        public ScriptedBrowserFallback(PlainString body) => _body = body;

        public int Calls { get; private set; }

        public Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result<PlainString>.Ok(_body));
        }
    }

    /// <summary>Replays scripted responses; records how many sends it served.</summary>
    private sealed class QueueHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _script;

        public QueueHandler(IEnumerable<HttpResponseMessage> script) =>
            _script = new Queue<HttpResponseMessage>(script);

        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(_script.Count > 0
                ? _script.Dequeue()
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    /// <summary>Policy factory whose clients are never used (pipeline path owns the wire).</summary>
    private sealed class NullPolicyFactory : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            new(new QueueHandler([]));
    }
}
