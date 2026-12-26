using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MostaqlK.Core;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.PlatformApi;

/// <summary>
/// Typed HttpClient over the admin Platform API v1 (consumer-key auth via
/// <c>X-Api-Key</c>). Maps RFC 9457 problem responses onto TG-004/005/006 and keeps
/// deserialization strict-but-tolerant: unknown fields are ignored, missing optionals
/// degrade to null so /fc rendering stays graceful.
/// </summary>
public sealed class PlatformApiHttpClient(HttpClient http, TelegramOptions options) : IPlatformApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    // Contract fallbacks when the API omits currency metadata (single-origin here).
    private const string DefaultCurrencyIso = "USD";
    private const string DefaultCurrencyPlacement = "suffix";

    // Defensive payload caps: the admin API is same-trust but a malformed/hostile
    // response must never amplify into unbounded SQLite rows or Telegram payloads.
    private const int MaxProjectsPerPage = 200;
    private const int MaxSkillsPerProject = 20;
    private const int MaxFieldChars = 2000;
    private const int MaxCatalogEntries = 500;
    private const int MaxPageTokenChars = 2048;

    /// <summary>
    /// Reads a JSON body tolerantly: malformed payloads (invalid JSON, wrong root shape
    /// for value types) surface as <c>Ok=false</c> so callers return the typed transient
    /// error instead of letting <see cref="JsonException"/> escape the Result contract
    /// and kill the caller's sync/update cycle.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "malformed-json-to-tuple")]
    private static async Task<(bool Ok, T? Value)> TryReadJsonAsync<T>(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return (true, await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return (false, default);
        }
    }

    /// <summary>Replaces unpaired UTF-16 surrogates — invalid Unicode that SQLite and Telegram reject.</summary>
    private static string? Sanitize(string? value) => Utf16Text.Sanitize(value);

    public async Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
        string? pageToken, string? filter, CancellationToken cancellationToken)
    {
        // fieldMask=* is mandatory: the contract's default projects mask strips
        // skills/categorySlug/description/budget — matching and card rendering need them.
        var query = new List<string> { "maxPageSize=100", "fieldMask=*" };
        if (!string.IsNullOrEmpty(pageToken))
        {
            query.Add($"pageToken={Uri.EscapeDataString(pageToken)}");
        }

        if (!string.IsNullOrEmpty(filter))
        {
            query.Add($"filter={Uri.EscapeDataString(filter)}");
        }

        var path = $"/api/v1/projects?{string.Join('&', query)}";
        return await FetchProjectPageAsync(path, cancellationToken);
    }

    public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
        string queryId, string? pageToken, CancellationToken cancellationToken)
    {
        var query = new List<string> { "maxPageSize=100", "fieldMask=*" };
        if (!string.IsNullOrEmpty(pageToken))
        {
            query.Add($"pageToken={Uri.EscapeDataString(pageToken)}");
        }

        var path = $"/api/v1/queries/{Uri.EscapeDataString(Sanitize(queryId) ?? string.Empty)}/projects?{string.Join('&', query)}";
        return FetchProjectPageAsync(path, cancellationToken);
    }

    /// <summary>Shared GET → ProjectPage mapping for every projects-feed endpoint.</summary>
    private async Task<PlatformApiResult<ProjectPage>> FetchProjectPageAsync(
        string pathAndQuery, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await SendAsync(request, cancellationToken);
        if (response is null)
        {
            return new PlatformApiResult<ProjectPage>(false, null, TelegramErrors.PlatformApiTransient());
        }

        if (!response.IsSuccessStatusCode)
        {
            var failure = MapFailure(response);
            return new PlatformApiResult<ProjectPage>(false, null, failure.Error, failure.NotFound);
        }

        var (ok, payload) = await TryReadJsonAsync<ProjectsResponse>(response, cancellationToken);
        if (!ok)
        {
            return new PlatformApiResult<ProjectPage>(false, null, TelegramErrors.PlatformApiTransient());
        }

        var nextPageToken = Sanitize(payload?.NextPageToken);
        if (nextPageToken is { Length: > MaxPageTokenChars })
        {
            nextPageToken = nextPageToken[..MaxPageTokenChars];
        }

        var projects = (payload?.Results ?? [])
            .Take(MaxProjectsPerPage)
            .Select(ToCachedProject)
            .Where(p => p is not null)
            .Select(p => p!)
            .ToArray();
        return new PlatformApiResult<ProjectPage>(
            true, new ProjectPage(projects, nextPageToken ?? string.Empty), null);
    }

    public async Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sources");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await SendAsync(request, cancellationToken);
        if (response is null)
        {
            return new PlatformApiResult<SourceList>(false, null, TelegramErrors.PlatformApiTransient());
        }

        if (!response.IsSuccessStatusCode)
        {
            var failure = MapFailure(response);
            return new PlatformApiResult<SourceList>(false, null, failure.Error, failure.NotFound);
        }

        var (ok, payload) = await TryReadJsonAsync<SourcesResponse>(response, cancellationToken);
        if (!ok)
        {
            return new PlatformApiResult<SourceList>(false, null, TelegramErrors.PlatformApiTransient());
        }

        var sources = (payload?.Results ?? payload?.Sources ?? [])
            .Take(MaxCatalogEntries)
            .Select(s => (Wire: s.SourceId, Id: TrySourceId(s.SourceId), Display: s.DisplayName, Iso: s.CurrencyIso, Placement: s.CurrencyPlacement, Caps: s.Capabilities))
            .Where(s => s.Id is not null)
            .Select(s => new SourceDescriptorDto(s.Id!.Value, s.Display ?? s.Wire!, s.Iso ?? DefaultCurrencyIso, s.Placement ?? DefaultCurrencyPlacement, s.Caps))
            .ToArray();
        return new PlatformApiResult<SourceList>(true, new SourceList(sources), null);
    }

    /// <summary>
    /// Subscription vocabulary = feed skill names (<c>/api/v1/skills</c>). NOT
    /// <c>/categories</c>: that endpoint serves canonical query-filter facet slugs which
    /// never appear in project <c>skills</c>/<c>categorySlug</c> — matching would be empty.
    /// </summary>
    public async Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/skills");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await SendAsync(request, cancellationToken);
        if (response is null)
        {
            return new PlatformApiResult<CategoryList>(false, null, TelegramErrors.PlatformApiTransient());
        }

        if (!response.IsSuccessStatusCode)
        {
            var failure = MapFailure(response);
            return new PlatformApiResult<CategoryList>(false, null, failure.Error, failure.NotFound);
        }

        var (ok, payload) = await TryReadJsonAsync<CategoriesResponse>(response, cancellationToken);
        if (!ok)
        {
            return new PlatformApiResult<CategoryList>(false, null, TelegramErrors.PlatformApiTransient());
        }

        var categories = (payload?.Results ?? payload?.Skills ?? payload?.Categories ?? [])
            .Take(MaxCatalogEntries)
            .Select(c => c.Slug is { Length: > 0 } slug
                ? new CategoryDto(slug, c.Labels?.Ar ?? slug, c.Labels?.En ?? slug)
                : null)
            .OfType<CategoryDto>()
            .ToArray();
        return new PlatformApiResult<CategoryList>(true, new CategoryList(categories), null);
    }

    public async Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
        string text, string? sourceId, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { text, sourceId }, Json);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

        using var response = await SendAsync(request, cancellationToken);
        if (response is null)
        {
            return new PlatformApiResult<SavedQueryRegistration>(false, null, TelegramErrors.PlatformApiTransient());
        }

        if (!response.IsSuccessStatusCode)
        {
            var failure = MapQueryFailure(response);
            return new PlatformApiResult<SavedQueryRegistration>(false, null, failure.Error, failure.NotFound);
        }

        var (ok, body) = await TryReadJsonAsync<QueryRegistrationResponse>(response, cancellationToken);
        if (!ok)
        {
            return new PlatformApiResult<SavedQueryRegistration>(false, null, TelegramErrors.PlatformApiTransient());
        }

        if (body is null)
        {
            return new PlatformApiResult<SavedQueryRegistration>(false, null, TelegramErrors.PlatformApiTransient());
        }

        // A 202 "validating" response legitimately carries an empty queryId — the row only
        // materializes after the off-request ping completes. Any other shape without an id
        // is a contract break and stays transient.
        if (body.QueryId is not { Length: > 0 }
            && !string.Equals(body.Status, "validating", StringComparison.Ordinal))
        {
            return new PlatformApiResult<SavedQueryRegistration>(false, null, TelegramErrors.PlatformApiTransient());
        }

        return new PlatformApiResult<SavedQueryRegistration>(true, new SavedQueryRegistration(
            Cap(Sanitize(body.QueryId)) ?? string.Empty,
            Cap(Sanitize(body.SourceId)) ?? string.Empty,
            Cap(Sanitize(body.Query)) ?? string.Empty,
            Cap(Sanitize(body.Status)) ?? string.Empty, body.ProjectCount, body.SubscriberCount,
            body.Validated, body.Cached), null);
    }

    public async Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
        string queryId, int delta, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { delta }, Json);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/queries/{Uri.EscapeDataString(Sanitize(queryId) ?? string.Empty)}/subscribers");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

        using var response = await SendAsync(request, cancellationToken);
        if (response is null)
        {
            return new PlatformApiResult<int>(false, 0, TelegramErrors.PlatformApiTransient());
        }

        if (!response.IsSuccessStatusCode)
        {
            var failure = MapFailure(response);
            return new PlatformApiResult<int>(false, 0, failure.Error, failure.NotFound);
        }

        var (ok, body) = await TryReadJsonAsync<SubscriberCountResponse>(response, cancellationToken);
        if (!ok)
        {
            return new PlatformApiResult<int>(false, 0, TelegramErrors.PlatformApiTransient());
        }

        return body?.SubscriberCount is { } count
            ? new PlatformApiResult<int>(true, count, null)
            : new PlatformApiResult<int>(false, 0, TelegramErrors.PlatformApiTransient());
    }

    /// <summary>
    /// Query-aware failure mapping: API-016 (422, the source rejected the query) gets its own
    /// error so the UX can say "the site refused this search" instead of "bad request".
    /// </summary>
    private static (DomainError? Error, bool NotFound) MapQueryFailure(HttpResponseMessage response)
    {
        if ((int)response.StatusCode == 422)
        {
            return (TelegramErrors.QueryRejected(), false);
        }

        return MapFailure(response);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    private async Task<HttpResponseMessage?> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null; // network/timeout → TG-004 transient
        }
    }

    private static (DomainError? Error, bool NotFound) MapFailure(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        (DomainError? Error, bool NotFound) result = status switch
        {
            404 => (TelegramErrors.PlatformApiDisabled(), true),
            400 => (TelegramErrors.PlatformApiBadRequest(), false),
            401 or 403 => (TelegramErrors.PlatformApiBadRequest(), false),
            429 => (TelegramErrors.PlatformApiTransient(), false),
            _ => (TelegramErrors.PlatformApiTransient(), false),
        };
        return result;
    }

    private static SourceId? TrySourceId(string? wire) =>
        !string.IsNullOrWhiteSpace(wire) && SourceId.TryFrom(PlainString.From(wire), out var id) ? id : null;

    private static CachedProject? ToCachedProject(ProjectSummaryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Title) || string.IsNullOrWhiteSpace(dto.Url))
        {
            return null;
        }

        // The item's own source declares its canonical-path grammar on the wire; an absent or
        // malformed pattern falls back to the /project/{id}-{slug} default both original
        // sources share, so pre-pattern payloads keep validating exactly as before.
        var urlPattern = CanonicalProjectUrlPattern.TryFrom(
            PlainString.From(dto.CanonicalUrlPattern ?? string.Empty), out var parsedPattern)
            ? parsedPattern
            : CanonicalProjectUrlPattern.Default;
        var urlPatternWire = urlPattern == CanonicalProjectUrlPattern.Default
            ? null
            : urlPattern.AsPlain().Value;
        if (!CanonicalProjectUrl.TryFrom(PlainString.From(dto.Url), urlPattern, out var url))
        {
            return null;
        }

        var sourceId = TrySourceId(dto.SourceId);
        var siteProjectId = Cap(Sanitize(dto.SiteProjectId ?? dto.ProjectId));
        if (sourceId is null || siteProjectId is not { Length: > 0 })
        {
            return null;
        }

        return new CachedProject(
            sourceId.Value,
            siteProjectId,
            Cap(Sanitize(dto.Title))!,
            Cap(Sanitize(dto.Description)),
            Cap(Sanitize(dto.CategorySlug)),
            Cap(Sanitize(dto.BudgetText)),
            Cap(Sanitize(dto.BudgetMin)),
            Cap(Sanitize(dto.BudgetMax)),
            Cap(Sanitize(dto.CurrencyIso)),
            dto.ProposalCount,
            Cap(Sanitize(dto.DurationText)),
            Cap(Sanitize(dto.OwnerRating)),
            url,
            Cap(Sanitize(dto.PublishedAtUtc ?? dto.FirstEnrichedAtUtc)),
            (dto.Skills ?? [])
                .Take(MaxSkillsPerProject)
                .Select(skill => Cap(Sanitize(skill)))
                .OfType<string>()
                .Where(skill => skill.Length > 0)
                .ToArray(),
            urlPatternWire);
    }

    /// <summary>Caps a sanitized field at <see cref="MaxFieldChars"/> UTF-16 units.</summary>
    private static string? Cap(string? value) =>
        value is { Length: > MaxFieldChars } ? value[..MaxFieldChars] : value;

    // ---- wire DTOs (tolerant mirrors of the Platform API contract) ----

    private sealed class ProjectsResponse
    {
        public List<ProjectSummaryDto>? Results { get; set; }
        public string? NextPageToken { get; set; }
    }

    private sealed class ProjectSummaryDto
    {
        public string? ProjectId { get; set; }
        public string? SourceId { get; set; }
        public string? SiteProjectId { get; set; }
        public string? Title { get; set; }
        public string? Url { get; set; }
        public string? CanonicalUrlPattern { get; set; }
        public string? PublishedAtUtc { get; set; }
        public string? Description { get; set; }
        public string? CategorySlug { get; set; }
        public string? BudgetText { get; set; }
        public string? BudgetMin { get; set; }
        public string? BudgetMax { get; set; }
        public string? CurrencyIso { get; set; }
        public string? CurrencyPlacement { get; set; }
        public long? ProposalCount { get; set; }
        public string? ProposalCountText { get; set; }
        public string? DurationText { get; set; }
        public string? OwnerRating { get; set; }
        public List<string>? Skills { get; set; }
        public string? FirstEnrichedAtUtc { get; set; }
    }

    private sealed class SourcesResponse
    {
        public List<SourceDto>? Results { get; set; }
        public List<SourceDto>? Sources { get; set; }
    }

    private sealed class SourceDto
    {
        public string? SourceId { get; set; }
        public string? DisplayName { get; set; }
        public string? CurrencyIso { get; set; }
        public string? CurrencyPlacement { get; set; }
        public Dictionary<string, string>? Capabilities { get; set; }
    }

    private sealed class CategoriesResponse
    {
        public List<CategoryDtoWire>? Results { get; set; }
        public List<CategoryDtoWire>? Skills { get; set; }
        public List<CategoryDtoWire>? Categories { get; set; }
    }

    private sealed class CategoryDtoWire
    {
        public string? Slug { get; set; }
        public CategoryLabelsWire? Labels { get; set; }
    }

    private sealed class CategoryLabelsWire
    {
        public string? Ar { get; set; }
        public string? En { get; set; }
    }

    private sealed class QueryRegistrationResponse
    {
        public string? QueryId { get; set; }
        public string? SourceId { get; set; }
        public string? Query { get; set; }
        public string? Status { get; set; }
        public int ProjectCount { get; set; }
        public int SubscriberCount { get; set; }
        public bool Validated { get; set; }
        public bool Cached { get; set; }
    }

    private sealed class SubscriberCountResponse
    {
        public int SubscriberCount { get; set; }
    }
}
