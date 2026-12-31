using System.Text;
using Microsoft.Playwright;
using MostaqlK.Admin.FeatureFlags;
using MostaqlK.Core;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;
using QueryString = MostaqlK.Types.Brands.QueryString;

namespace MostaqlK.Admin.Infrastructure;

/// <summary>
/// Admin-host <see cref="ISourceTransportContribution"/> (<see cref="TransportTier.Custom"/>)
/// and <see cref="IElharefaBrowserFallback"/>: a real Chromium fetch of the Elharefa JSON API
/// used ONLY when the primary <see cref="ElharefaFetcher"/> path hits a non-terminal failure
/// (bot block, TLS fingerprinting, transport error). Runs strictly inside
/// <see cref="SourceTransportPipeline"/> so Ladder-A SSRF/same-site/rate/size guards cannot be
/// bypassed, and stays gated behind <see cref="AdminFlags.OpsSourcesElharefaBrowserFallback"/>
/// (default <c>Off</c> / safe default <c>False</c>).
/// </summary>
public sealed class PlaywrightElharefaBrowserFallback
    : IElharefaBrowserFallback, ISourceTransportContribution, IAsyncDisposable
{
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(30);
    private const int MaxBodyChars = 8_000_000;
    private static readonly TransportSendOptions PipelineOptions = new(
        DeadlineBudgetMs.From(PlainInt.From(40_000)),
        TransportCostUnits.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(1)),
        PlainBool.False);

    private readonly IFeatureFlagEvaluator _flags;
    private readonly IHttpClientPolicyFactory? _policies;
    private readonly Lazy<SourceTransportPipeline>? _pipeline;
    private readonly CustomTransportDescriptor? _descriptor;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private bool _disposed;

    /// <summary>Initializes the fallback over the host flag evaluator and optional policy factory.</summary>
    public PlaywrightElharefaBrowserFallback(
        IFeatureFlagEvaluator flags,
        IHttpClientPolicyFactory? policies = null)
    {
        ArgumentNullException.ThrowIfNull(flags);
        _flags = flags;
        _policies = policies;
        if (policies is not null)
        {
            _descriptor = new CustomTransportDescriptor(ElharefaSource.Instance, Key);
            _pipeline = new Lazy<SourceTransportPipeline>(() =>
            {
                var registry = new TransportPluginRegistry(UnavailableCffiHttpEngine.Instance, [this]);
                return new SourceTransportPipeline(registry, UnavailableCffiHttpEngine.Instance, policies);
            }, LazyThreadSafetyMode.ExecutionAndPublication);
        }
    }

    /// <inheritdoc />
    public TransportPluginKey Key => ElharefaSource.BrowserFallbackPluginKey;

    /// <inheritdoc />
    public ITransportPlugin CreatePlugin(ISourceDescriptor descriptor) => new PlaywrightTransportPlugin(this);

    /// <inheritdoc />
    public async Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        if (!_flags.IsEnabled(AdminFlags.OpsSourcesElharefaBrowserFallback).Value)
        {
            return DisabledResult(url);
        }

        if (_pipeline is not null && _descriptor is not null)
        {
            // Route through the cached singleton SourceTransportPipeline with TransportTier.Custom
            // so every Ladder-A guard (approved URI, public IP, redirect cap, byte cap, deadline)
            // is enforced without allocating a registry or pipeline per call.
            var outcome = await _pipeline.Value.SendAsync(
                _descriptor,
                new TransportSendRequest(
                    HttpMethod.Get,
                    new Uri(url.Primitive.Value),
                    [],
                    null,
                    NavigationTimeout,
                    HttpContentLimits.MaximumHtmlBytes),
                PipelineOptions,
                cancellationToken).ConfigureAwait(false);

            return outcome switch
            {
                TransportAttemptOutcome.Won won => Result<PlainString>.Ok(
                    PlainString.From(Encoding.UTF8.GetString(won.Response.Body))),
                TransportAttemptOutcome.Exhausted exhausted => Result<PlainString>.Err(exhausted.LastError),
                _ => throw new InvalidOperationException("TransportAttemptOutcome is total: Won or Exhausted."),
            };
        }

        return await FetchRawAsync(url, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<PlainString>> FetchRawAsync(HttpUrl url, CancellationToken cancellationToken)
    {
        if (!_flags.IsEnabled(AdminFlags.OpsSourcesElharefaBrowserFallback).Value)
        {
            return DisabledResult(url);
        }

        try
        {
            var browser = await EnsureBrowserAsync(cancellationToken).ConfigureAwait(false);
            if (browser is null)
            {
                return DisabledResult(url);
            }

            await using var context = await browser.NewContextAsync().ConfigureAwait(false);
            var page = await context.NewPageAsync().ConfigureAwait(false);
            await page.GotoAsync(
                    url.Primitive.Value,
                    new PageGotoOptions
                    {
                        WaitUntil = WaitUntilState.DOMContentLoaded,
                        Timeout = (float)NavigationTimeout.TotalMilliseconds,
                    })
                .ConfigureAwait(false);

            var body = await page
                .EvaluateAsync<string>("() => document.body ? document.body.innerText : ''")
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(body))
            {
                return Result<PlainString>.Err(HttpErrors.Unexpected(
                    url,
                    new InvalidDataException("Elharefa browser fallback returned an empty body."),
                    ElharefaSource.Instance.DisplayNameAr));
            }

            if (body.Length > MaxBodyChars)
            {
                return Result<PlainString>.Err(HttpErrors.Unexpected(
                    url,
                    new InvalidDataException("Elharefa browser fallback body exceeded the size cap."),
                    ElharefaSource.Instance.DisplayNameAr));
            }

            return Result<PlainString>.Ok(PlainString.From(body));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<PlainString>.Err(HttpErrors.Unexpected(url, ex, ElharefaSource.Instance.DisplayNameAr));
        }
    }

    private static Result<PlainString> DisabledResult(HttpUrl url) =>
        Result<PlainString>.Err(HttpErrors.Unexpected(
            url,
            new InvalidOperationException(
                "Elharefa browser fallback is disabled (ops.sources.elharefa_fallback.enabled is off)."),
            ElharefaSource.Instance.DisplayNameAr));

    /// <summary>
    /// Lazily launches Chromium once per host lifetime. Returns null when the
    /// runtime is unavailable (browsers not installed, headless unsupported) so
    /// the caller degrades to the primary error instead of crashing ingestion.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Unavailable Playwright/Chromium runtime degrades cleanly to null")]
    private async Task<IBrowser?> EnsureBrowserAsync(CancellationToken cancellationToken)
    {
        if (_browser is { IsConnected: true })
        {
            return _browser;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_browser is { IsConnected: true })
            {
                return _browser;
            }

            _playwright ??= await Playwright.CreateAsync().ConfigureAwait(false);
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
            }).ConfigureAwait(false);
            return _browser;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Mark(
                PlainString.From("Elharefa.PlaywrightUnavailable"),
                PlainString.From("W"),
                new { Error = ex.GetType().Name });
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class PlaywrightTransportPlugin(PlaywrightElharefaBrowserFallback owner) : ITransportPlugin
    {
        public EffectiveTransportTier Tier => EffectiveTransportTier.Custom;
        public TransportCostUnits CostUnits { get; } = TransportCostUnits.From(PlainInt.From(5));
        public PlainBool IsAvailable => owner._flags.IsEnabled(AdminFlags.OpsSourcesElharefaBrowserFallback);
        public NonNegativeInt MaxRetries => NonNegativeInt.Zero;

        public async Task<Result<TransportSendResponse>> SendAsync(
            ISourceDescriptor descriptor,
            TransportSendRequest request,
            CancellationToken cancellationToken)
        {
            if (!HttpUrl.TryFrom(PlainString.From(request.Url.AbsoluteUri), out var httpUrl))
            {
                return Result<TransportSendResponse>.Err(TransportErrors.SecurityViolation(
                    NonEmptyString.From(PlainString.From(request.Url.AbsoluteUri)),
                    NonEmptyString.From(PlainString.From("invalid browser fallback URL"))));
            }

            var result = await owner.FetchRawAsync(httpUrl, cancellationToken).ConfigureAwait(false);
            if (result.IsError.Value)
            {
                return Result<TransportSendResponse>.Err(result.Error);
            }

            var bytes = Encoding.UTF8.GetBytes(result.Value.Value);
            if (bytes.LongLength > request.MaxBodyBytes.Value)
            {
                return Result<TransportSendResponse>.Err(TransportErrors.ResponseTooLarge(
                    httpUrl, ByteSize.From(PlainLong.From(bytes.LongLength))));
            }

            return Result<TransportSendResponse>.Ok(new TransportSendResponse(
                HttpStatusCodeValue.From(PlainInt.From(200)),
                [new KeyValuePair<string, string>("Content-Type", "application/json; charset=utf-8")],
                bytes));
        }
    }

    private sealed class CustomTransportDescriptor(ISourceDescriptor inner, TransportPluginKey pluginKey)
        : ISourceDescriptor
    {
        public SourceId Id => inner.Id;
        public NonEmptyString DisplayNameAr => inner.DisplayNameAr;
        public NonEmptyString DisplayNameLatin => inner.DisplayNameLatin;
        public NonEmptyString? TaglineAr => inner.TaglineAr;
        public PlainString DescriptionAr => inner.DescriptionAr;
        public DomainName Domain => inner.Domain;
        public NonEmptyString RailGlyph => inner.RailGlyph;
        public NonEmptyString RailIconImageName => inner.RailIconImageName;
        public NonEmptyString ToastBannerImageName => inner.ToastBannerImageName;
        public BrandTokenSet Brands => inner.Brands;
        public PollIntervalSeconds MinSafePollIntervalSeconds => inner.MinSafePollIntervalSeconds;
        public RateLimitRpm DefaultRequestsPerMinute => inner.DefaultRequestsPerMinute;
        public RateLimitRpm MaxRequestsPerMinute => inner.MaxRequestsPerMinute;
        public NonEmptyString CurrencySuffix => inner.CurrencySuffix;
        public CurrencyIso Currency => inner.Currency;
        public UppercaseString CurrencyIsoCode => inner.CurrencyIsoCode;
        public LanguageTag PrimaryLanguage => inner.PrimaryLanguage;
        public CurrencyPlacement CurrencyPlacement => inner.CurrencyPlacement;
        public NonEmptyString? OwnerFallbackMeta => inner.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => inner.Capabilities;
        public TransportRequirement Transport { get; } = new(TransportTier.Custom, null, pluginKey);
        public SourceCapabilityManifest CapabilityManifest => inner.CapabilityManifest;
        public MostaqlK.Core.Terminology.SourceLexicon Lexicon => inner.Lexicon;
        public MostaqlK.Core.Parsing.ParseProfile Profile => inner.Profile;
        public MostaqlK.Core.Parsing.SelectorMap Selectors => inner.Selectors;
        public ProfileCanon? ProfileCanon => inner.ProfileCanon;
        public IReadOnlyList<FieldSpec> SchemaMap => inner.SchemaMap;
        public SecretKey CookieSecretKey => inner.CookieSecretKey;
        public CookieName? SessionCookieName => inner.SessionCookieName;
        public SecretKey? LegacyCookieSecretKey => inner.LegacyCookieSecretKey;
        public NonEmptyString LegacyCookieEnvInlineVar => inner.LegacyCookieEnvInlineVar;
        public NonEmptyString LegacyCookieEnvFileVar => inner.LegacyCookieEnvFileVar;
        public NonEmptyString SettingsContainerId => inner.SettingsContainerId;
        public NonEmptyString UserAgent => inner.UserAgent;
        public NonEmptyString AcceptHeader => inner.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => inner.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand => inner.InternalIdBand;
        public PositiveLong InternalIdCapacity => inner.InternalIdCapacity;
        public CanonicalProjectUrlPattern CanonicalProjectUrlPattern => inner.CanonicalProjectUrlPattern;
        public HttpUrl BuildListingUrl(QueryString? queryParams) => inner.BuildListingUrl(queryParams);
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => inner.BuildProjectUrl(siteProjectId);
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) => inner.BuildCanonicalProjectUrl(siteProjectId, title);
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => inner.BuildAbsoluteUrl(pathOrUrl);
        public PlainBool IsSameSiteUrl(HttpUrl url) => inner.IsSameSiteUrl(url);
        public IReadOnlyList<DomainName> AttachmentContentHosts => inner.AttachmentContentHosts;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => inner.FilterFacets;
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => inner.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) => inner.ParseFacetSelection(queryParams);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_browser is not null)
        {
            await _browser.CloseAsync().ConfigureAwait(false);
        }

        _playwright?.Dispose();
        _gate.Dispose();
    }
}
