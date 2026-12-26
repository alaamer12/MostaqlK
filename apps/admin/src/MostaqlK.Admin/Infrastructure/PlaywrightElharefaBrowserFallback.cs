using Microsoft.Playwright;
using MostaqlK.Admin.FeatureFlags;
using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;

namespace MostaqlK.Admin.Infrastructure;

/// <summary>
/// Admin-host <see cref="IElharefaBrowserFallback"/>: a real Chromium fetch of
/// the Elharefa JSON API used ONLY when the primary
/// <see cref="ElharefaFetcher"/> path fails (bot block, TLS fingerprinting,
/// transport error). It is gated twice so it can never run on the happy path:
/// the caller only invokes it after a primary failure, and
/// <see cref="AdminFlags.OpsSourcesElharefaBrowserFallback"/> must resolve ON —
/// the flag ships <c>Off</c> with a <c>False</c> safe default.
/// <para>
/// The browser navigates to the API URL itself (the JSON renders as document
/// text) — no HTML parsing, no network interception, no page scripts beyond
/// what the JSON viewer needs. One lazily-launched browser serves all calls;
/// every call gets a fresh incognito-style context that is disposed after use.
/// </para>
/// </summary>
public sealed class PlaywrightElharefaBrowserFallback : IElharefaBrowserFallback, IAsyncDisposable
{
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(30);
    private const int MaxBodyChars = 8_000_000;

    private readonly IFeatureFlagEvaluator _flags;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private bool _disposed;

    /// <summary>Initializes the fallback over the host flag evaluator.</summary>
    public PlaywrightElharefaBrowserFallback(IFeatureFlagEvaluator flags)
    {
        ArgumentNullException.ThrowIfNull(flags);
        _flags = flags;
    }

    /// <inheritdoc />
    public async Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken)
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
        catch (Exception)
        {
            return null;
        }
        finally
        {
            _gate.Release();
        }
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
