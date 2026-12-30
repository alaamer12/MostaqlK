using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MostaqlK.Core;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.PlatformApi;

/// <summary>
/// Typed HttpClient over the admin Platform API v1 (consumer-key auth via
/// <c>X-Api-Key</c>). Preserves encrypted page tokens verbatim, preserves
/// <see cref="CurrencyPlacement"/>/<see cref="ProposalCount"/>/Medallion v16 shapes,
/// sends <c>Idempotency-Key</c> on mutations, honors <c>ETag</c>/<c>If-None-Match</c>
/// (<c>304 Not Modified</c> = cache hit), and preserves underlying exceptions in
/// <see cref="DomainError.Cause"/>.
/// </summary>
public sealed class PlatformApiHttpClient(HttpClient http, TelegramOptions options) : IPlatformApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly CurrencyIso DefaultCurrencyIso = CurrencyIso.Usd;

    private const int MaxProjectsPerPage = 200;
    private const int MaxSkillsPerProject = 20;
    private const int MaxFieldChars = 2000;
    private const int MaxCatalogEntries = 500;

    private readonly ConcurrentDictionary<string, (string ETag, object Value)> _etagCache = new(StringComparer.Ordinal);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "malformed-json-to-tuple")]
    private static async Task<(bool Ok, T? Value, Exception? Error)> TryReadJsonAsync<T>(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return (true, await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken), null);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return (false, default, ex);
        }
    }

    private static string? Sanitize(string? value) =>
        value is null ? null : Utf16Text.Sanitize(PlainString.From(value))?.Value;

    public async Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
        string? pageToken, string? filter, CancellationToken cancellationToken)
    {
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

    private async Task<PlatformApiResult<ProjectPage>> FetchProjectPageAsync(
        string pathAndQuery, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<ProjectPage>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapFailure(response);
                return PlatformApiResult<ProjectPage>.Fail(failure.Error!, failure.NotFound);
            }

            var (ok, payload, jsonError) = await TryReadJsonAsync<ProjectsResponse>(response, cancellationToken);
            if (!ok)
            {
                return PlatformApiResult<ProjectPage>.Fail(TelegramErrors.PlatformApiTransient(jsonError));
            }

            // Never truncate opaque encrypted page tokens — truncation corrupts AES-GCM payloads.
            var nextPageToken = Sanitize(payload?.NextPageToken) ?? string.Empty;

            var projects = (payload?.Results ?? [])
                .Take(MaxProjectsPerPage)
                .Select(ToCachedProject)
                .Where(p => p is not null)
                .Select(p => p!)
                .ToArray();
            return PlatformApiResult<ProjectPage>.Ok(new ProjectPage(projects, nextPageToken));
        }
    }

    public async Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "/api/v1/sources";
        using var request = new HttpRequestMessage(HttpMethod.Get, cacheKey);
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ApplyIfNoneMatch(request, cacheKey);

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<SourceList>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (response.StatusCode == HttpStatusCode.NotModified
                && _etagCache.TryGetValue(cacheKey, out var cached)
                && cached.Value is SourceList cachedSources)
            {
                return PlatformApiResult<SourceList>.CacheHit(cachedSources);
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapFailure(response);
                return PlatformApiResult<SourceList>.Fail(failure.Error!, failure.NotFound);
            }

            var (ok, payload, jsonError) = await TryReadJsonAsync<SourcesResponse>(response, cancellationToken);
            if (!ok)
            {
                return PlatformApiResult<SourceList>.Fail(TelegramErrors.PlatformApiTransient(jsonError));
            }

            var sources = (payload?.Results ?? payload?.Sources ?? [])
                .Take(MaxCatalogEntries)
                .Select(ToSourceDescriptor)
                .OfType<SourceDescriptorDto>()
                .ToArray();
            var list = new SourceList(sources);
            StoreETag(cacheKey, response, list);
            return PlatformApiResult<SourceList>.Ok(list);
        }
    }

    public async Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "/api/v1/skills";
        using var request = new HttpRequestMessage(HttpMethod.Get, cacheKey);
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ApplyIfNoneMatch(request, cacheKey);

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<CategoryList>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (response.StatusCode == HttpStatusCode.NotModified
                && _etagCache.TryGetValue(cacheKey, out var cached)
                && cached.Value is CategoryList cachedCategories)
            {
                return PlatformApiResult<CategoryList>.CacheHit(cachedCategories);
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapFailure(response);
                return PlatformApiResult<CategoryList>.Fail(failure.Error!, failure.NotFound);
            }

            var (ok, payload, jsonError) = await TryReadJsonAsync<CategoriesResponse>(response, cancellationToken);
            if (!ok)
            {
                return PlatformApiResult<CategoryList>.Fail(TelegramErrors.PlatformApiTransient(jsonError));
            }

            var categories = (payload?.Results ?? payload?.Skills ?? payload?.Categories ?? [])
                .Take(MaxCatalogEntries)
                .Select(c => c.Slug is { Length: > 0 } slug
                    ? new CategoryDto(slug, c.Labels?.Ar ?? slug, c.Labels?.En ?? slug)
                    : null)
                .OfType<CategoryDto>()
                .ToArray();
            var list = new CategoryList(categories);
            StoreETag(cacheKey, response, list);
            return PlatformApiResult<CategoryList>.Ok(list);
        }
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

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<SavedQueryRegistration>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapQueryFailure(response);
                return PlatformApiResult<SavedQueryRegistration>.Fail(failure.Error!, failure.NotFound);
            }

            var (ok, body, jsonError) = await TryReadJsonAsync<QueryRegistrationResponse>(response, cancellationToken);
            if (!ok || body is null)
            {
                return PlatformApiResult<SavedQueryRegistration>.Fail(TelegramErrors.PlatformApiTransient(jsonError));
            }

            if (body.QueryId is not { Length: > 0 }
                && !string.Equals(body.Status, "validating", StringComparison.Ordinal))
            {
                return PlatformApiResult<SavedQueryRegistration>.Fail(TelegramErrors.PlatformApiTransient());
            }

            return PlatformApiResult<SavedQueryRegistration>.Ok(new SavedQueryRegistration(
                Cap(Sanitize(body.QueryId)) ?? string.Empty,
                Cap(Sanitize(body.SourceId)) ?? string.Empty,
                Cap(Sanitize(body.Query)) ?? string.Empty,
                Cap(Sanitize(body.Status)) ?? string.Empty, body.ProjectCount, body.SubscriberCount,
                body.Validated, body.Cached));
        }
    }

    public async Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
        string queryId, int delta, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { delta }, Json);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/queries/{Uri.EscapeDataString(Sanitize(queryId) ?? string.Empty)}/subscribers");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Add("Idempotency-Key", $"tgs-{Guid.NewGuid():N}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<int>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapFailure(response);
                return PlatformApiResult<int>.Fail(failure.Error!, failure.NotFound);
            }

            var (ok, body, jsonError) = await TryReadJsonAsync<SubscriberCountResponse>(response, cancellationToken);
            if (!ok || body?.SubscriberCount is not { } count)
            {
                return PlatformApiResult<int>.Fail(TelegramErrors.PlatformApiTransient(jsonError));
            }

            return PlatformApiResult<int>.Ok(count);
        }
    }

    public async Task<PlatformApiResult<bool>> RecordUpgradeIntentAsync(
        TelegramChatId chatId,
        UpgradeActionKey actionKey,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            subjectKey = $"telegram:{chatId.Primitive.Value}",
            actionKey = actionKey.ToString(),
            surface = "telegram_bot",
        }, Json);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents");
        request.Headers.Add("X-Api-Key", options.ApiKey);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

        var (response, sendError) = await SendAsync(request, cancellationToken);
        using (response)
        {
            if (response is null)
            {
                return PlatformApiResult<bool>.Fail(TelegramErrors.PlatformApiTransient(sendError));
            }

            if (!response.IsSuccessStatusCode)
            {
                var failure = MapFailure(response);
                return PlatformApiResult<bool>.Fail(failure.Error!, failure.NotFound);
            }

            return PlatformApiResult<bool>.Ok(true);
        }
    }

    private void ApplyIfNoneMatch(HttpRequestMessage request, string cacheKey)
    {
        if (_etagCache.TryGetValue(cacheKey, out var cached)
            && !string.IsNullOrWhiteSpace(cached.ETag)
            && EntityTagHeaderValue.TryParse(cached.ETag, out var parsed))
        {
            request.Headers.IfNoneMatch.Add(parsed);
        }
    }

    private void StoreETag(string cacheKey, HttpResponseMessage response, object value)
    {
        var etag = response.Headers.ETag?.ToString();
        if (!string.IsNullOrWhiteSpace(etag))
        {
            _etagCache[cacheKey] = (etag, value);
        }
    }

    private static (DomainError? Error, bool NotFound) MapQueryFailure(HttpResponseMessage response) =>
        (int)response.StatusCode == 422
            ? (TelegramErrors.QueryRejected(), false)
            : MapFailure(response);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "http-send-failure-to-transient-error")]
    private async Task<(HttpResponseMessage? Response, Exception? Error)> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return (await http.SendAsync(request, cancellationToken), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, ex);
        }
    }

    private static (DomainError? Error, bool NotFound) MapFailure(HttpResponseMessage response) =>
        (int)response.StatusCode switch
        {
            404 => (TelegramErrors.PlatformApiDisabled(), true),
            400 or 401 or 403 => (TelegramErrors.PlatformApiBadRequest(), false),
            _ => (TelegramErrors.PlatformApiTransient(), false),
        };

    private static SourceId? TrySourceId(string? wire) =>
        !string.IsNullOrWhiteSpace(wire) && SourceId.TryFrom(PlainString.From(wire), out var id) ? id : null;

    private static CurrencyPlacement ParseCurrencyPlacement(string? raw) =>
        string.Equals(raw?.Trim(), "prefix", StringComparison.OrdinalIgnoreCase)
            ? CurrencyPlacement.Prefix
            : CurrencyPlacement.Suffix;

    private static SourceDescriptorDto? ToSourceDescriptor(SourceDto dto)
    {
        if (TrySourceId(dto.SourceId) is not { } sourceId)
        {
            return null;
        }

        var displayName = NonEmptyString.TryFrom(PlainString.From(Sanitize(dto.DisplayName) ?? string.Empty), out var dn)
            ? dn
            : NonEmptyString.From(PlainString.From(sourceId.ToString()));
        var displayNameEn = dto.DisplayNameEn is { Length: > 0 } en
            ? PlainString.From(Sanitize(en) ?? en)
            : (PlainString?)null;
        var currencyIso = dto.CurrencyIso is { Length: > 0 } iso
            && CurrencyIso.TryFrom(PlainString.From(iso), out var parsedIso)
            ? parsedIso
            : DefaultCurrencyIso;
        var placement = ParseCurrencyPlacement(dto.CurrencyPlacement);
        CanonicalProjectUrlPattern? urlPattern =
            !string.IsNullOrWhiteSpace(dto.CanonicalUrlPattern)
            && CanonicalProjectUrlPattern.TryFrom(PlainString.From(dto.CanonicalUrlPattern), out var parsedPattern)
                ? parsedPattern
                : null;

        IReadOnlyDictionary<CapabilityId, CapabilityAvailability>? capabilities = null;
        if (dto.Capabilities is { Count: > 0 })
        {
            var map = new Dictionary<CapabilityId, CapabilityAvailability>(dto.Capabilities.Count);
            foreach (var (key, value) in dto.Capabilities)
            {
                if (!CapabilityId.TryFrom(PlainString.From(key), out var capId))
                {
                    continue;
                }

                map[capId] = value switch
                {
                    "Full" or "Public" => CapabilityAvailability.Public,
                    "Partial" or "AuthenticatedOnly" => CapabilityAvailability.Partial,
                    _ => CapabilityAvailability.Unsupported,
                };
            }

            capabilities = map;
        }

        return new SourceDescriptorDto(
            sourceId,
            displayName,
            currencyIso,
            placement,
            capabilities,
            displayNameEn,
            urlPattern);
    }

    private static CachedProject? ToCachedProject(ProjectSummaryDto dto)
    {
        var titleRaw = Cap(Sanitize(dto.Title));
        if (string.IsNullOrWhiteSpace(titleRaw) || string.IsNullOrWhiteSpace(dto.Url))
        {
            return null;
        }

        CanonicalProjectUrlPattern? parsedPatternOrNull =
            CanonicalProjectUrlPattern.TryFrom(PlainString.From(dto.CanonicalUrlPattern ?? string.Empty), out var parsedPattern)
                ? parsedPattern
                : null;
        var urlPattern = parsedPatternOrNull ?? CanonicalProjectUrlPattern.Default;
        if (!CanonicalProjectUrl.TryFrom(PlainString.From(dto.Url), urlPattern, out var url))
        {
            return null;
        }

        var sourceId = TrySourceId(dto.SourceId);
        var siteProjectIdRaw = Cap(Sanitize(dto.SiteProjectId ?? dto.ProjectId));
        if (sourceId is null
            || siteProjectIdRaw is not { Length: > 0 }
            || !long.TryParse(siteProjectIdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pidNum)
            || !SiteProjectId.TryFrom(PlainLong.From(pidNum), out var typedProjectId))
        {
            return null;
        }

        CurrencyIso? currencyIso = dto.CurrencyIso is { Length: > 0 } cur
            && CurrencyIso.TryFrom(PlainString.From(cur), out var parsedCur)
            ? parsedCur
            : null;
        ProposalCount? proposalCount = dto.ProposalCount is { } pc && pc >= 0 && pc <= int.MaxValue
            ? ProposalCount.From(PlainInt.From((int)pc))
            : null;

        var publishedRaw = dto.PublishedAtUtc ?? dto.FirstEnrichedAtUtc;
        UtcTimestamp? publishedAt = publishedRaw is not null
            && CanonicalTimestamp.TryParseUtc(publishedRaw, out var parsedPublished)
            ? UtcTimestamp.From(UtcInstant.From(parsedPublished))
            : null;

        var budgetShape = dto.BudgetShape is { Length: > 0 } bs
            ? BudgetShapeKindExtensions.ParseOrDefault(PlainString.From(bs))
            : BudgetShapeKind.Unknown;
        var durationShape = dto.DurationShape is { Length: > 0 } ds
            ? DurationShapeKindExtensions.ParseOrDefault(PlainString.From(ds))
            : DurationShapeKind.Unknown;
        var clientIdentityState = dto.ClientIdentityState is { Length: > 0 } cis
            ? ClientIdentityStateExtensions.ParseOrDefault(PlainString.From(cis))
            : ClientIdentityState.Unknown;

        var skills = (dto.Skills ?? [])
            .Take(MaxSkillsPerProject)
            .Select(skill => Cap(Sanitize(skill)))
            .OfType<string>()
            .Where(skill => !string.IsNullOrWhiteSpace(skill))
            .Select(skill => SkillName.From(PlainString.From(skill)))
            .ToArray();

        return new CachedProject(
            sourceId.Value,
            typedProjectId,
            ProjectTitle.From(PlainString.From(titleRaw)),
            ToPlainOrNull(Cap(Sanitize(dto.Description))),
            ToPlainOrNull(Cap(Sanitize(dto.CategorySlug))),
            ToPlainOrNull(Cap(Sanitize(dto.BudgetText))),
            ToPlainOrNull(Cap(Sanitize(dto.BudgetMin))),
            ToPlainOrNull(Cap(Sanitize(dto.BudgetMax))),
            currencyIso,
            proposalCount,
            ToPlainOrNull(Cap(Sanitize(dto.DurationText))),
            ToPlainOrNull(Cap(Sanitize(dto.OwnerRating))),
            url,
            publishedAt,
            skills,
            parsedPatternOrNull,
            ParseCurrencyPlacement(dto.CurrencyPlacement),
            ToPlainOrNull(Cap(Sanitize(dto.ProposalCountText))),
            budgetShape,
            durationShape,
            clientIdentityState,
            ToPlainOrNull(Cap(Sanitize(dto.SourceDisplayName))));
    }

    private static PlainString? ToPlainOrNull(string? value) =>
        value is null ? null : PlainString.From(value);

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
        public string? SourceDisplayName { get; set; }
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
        public string? BudgetShape { get; set; }
        public string? CurrencyIso { get; set; }
        public string? CurrencyPlacement { get; set; }
        public long? ProposalCount { get; set; }
        public string? ProposalCountText { get; set; }
        public string? DurationText { get; set; }
        public string? DurationShape { get; set; }
        public string? ClientIdentityState { get; set; }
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
        public string? DisplayNameEn { get; set; }
        public string? CurrencyIso { get; set; }
        public string? CurrencyPlacement { get; set; }
        public string? CanonicalUrlPattern { get; set; }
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
