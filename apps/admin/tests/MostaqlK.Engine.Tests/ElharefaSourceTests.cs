using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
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
        var url = ElharefaSource.Instance.BuildApiDetailUrl("وظيفة تسويق رقمي 60a4d940b0");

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
            ElharefaSource.Instance.BuildApiListUrl(2, 24));
    }

    [Fact]
    public void ApiBase_UsesEnvOverride_WhenAbsoluteHttpUrl()
    {
        ProcessEnvironment.OverrideReaderForTests(name =>
            string.Equals(name, "MOSTAQLK_ELHAREFA_API_BASE_URL", StringComparison.Ordinal) ? LoopbackApi : null);
        try
        {
            var source = new ElharefaSource();
            Assert.Equal(LoopbackApi, source.ApiBase);
            Assert.Equal(
                LoopbackApi + "/jobs?Index=0&Size=24",
                source.BuildApiListUrl(0, 24));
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
            Assert.Equal(ApiRoot, new ElharefaSource().ApiBase);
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
        Assert.Equal("Elharefa client", details.Owner.Name.Value);
        Assert.NotNull(details.EnrichedAt);
        Assert.NotNull(details.DeliveryDays);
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

    // ---------- Helpers ----------

    private static bool HasAttr(ScrapedAttributeValue attribute, string key, string value) =>
        string.Equals(attribute.Key.Primitive.Value, key, StringComparison.Ordinal)
        && string.Equals(attribute.RawValue?.Value, value, StringComparison.Ordinal);

    private static SourceProjectId ProjectIdFor(string jobId)
    {
        Assert.True(ElharefaSource.TrySiteProjectIdFromJobId(jobId, out var siteId));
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
