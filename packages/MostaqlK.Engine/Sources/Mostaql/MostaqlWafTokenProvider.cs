using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The platform half of a token mint: open a challenge URL in a JS-capable engine, hand back the
/// cookie the site set. Kept as one method on purpose — everything about <i>how</i> (WebView2 on
/// Windows, Android WebView on Android, the automation-flag arguments, the cookie read) is a platform
/// fact and belongs in a `Platforms/` variant, never in this module's shared half.
/// </summary>
public interface ITokenMint
{
    /// <summary>False on a platform with no JS-capable engine wired yet; the caller then reports honestly.</summary>
    public bool IsAvailable { get; }

    /// <summary>
    /// Opens <paramref name="url"/>, waits for <paramref name="cookieName"/>, returns its value or null.
    /// <para>
    /// <paramref name="userAgent"/> is part of the contract rather than an engine detail because the
    /// token is issued <i>to a client</i>: the value minted here is replayed by the fetcher under the
    /// descriptor's own <c>UserAgent</c>, so the engine must be told that same identity or the two
    /// halves of one session disagree. Measured 2026-11-06: both orderings pass today, and the
    /// self-consistent one is what ships.
    /// </para>
    /// </summary>
    public Task<string?> MintAsync(string url, string cookieName, string userAgent, CancellationToken cancellationToken);
}

/// <summary>
/// Mostaql's AWS WAF token bootstrap (R1.10 / D53): mint <c>aws-waf-token</c> once, carry it, and
/// re-mint reactively whenever a 202 comes back. The prior art this ports is the owner's own
/// <c>mostaql_f_scraper</c>, whose log shows 30 challenges against 8 bootstraps — so the mint is
/// rare and the cache is what makes the route affordable.
/// <para>
/// What is real here: the kill switch (D54 — shipped ON, per the owner's ruling, with the switch
/// available), single-flight, the TTL cache, and the counters. What is <b>not</b> real yet: the mint
/// itself. <see cref="ITokenMint.IsAvailable"/> is false until the platform half lands, and this
/// provider returns null rather than pretending, so the fetcher keeps its typed challenge error and
/// the app never claims a capability it cannot perform.
/// </para>
/// </summary>
public sealed class MostaqlWafTokenProvider : IWafTokenProvider
{
    /// <summary>
    /// The prior scraper assumes 300 s and lets a 202 correct it; the same posture here, as a named
    /// constant a successor can see is tuned rather than derived (§4.8).
    /// </summary>
    public const int TokenTtlSeconds = 300;

    public const string TokenCookie = "aws-waf-token";

    /// <summary>Settings key for the per-source kill switch; the literal lives in the module's settings-keys file.</summary>
    public const string KillSwitchKey = MostaqlK.Sources.Mostaql.Contributions.MostaqlSettingsKeys.WafBootstrapEnabled;

    private readonly ISettingsRepository _settings;
    private readonly ITokenMint _mint;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _cachedToken;
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private int _mintAttempts;
    private int _mintSuccesses;

    public MostaqlWafTokenProvider(ISettingsRepository settings, ITokenMint mint)
    {
        _settings = settings;
        _mint = mint;
    }

    public SourceId Source => MostaqlSource.Instance.Id;

    public string TokenCookieName => TokenCookie;

    /// <summary>
    /// On by default (D54) and switched off per source from Settings. Availability is ANDed in, so a
    /// platform with no JS engine never advertises a path it will fail on.
    /// </summary>
    public bool IsEnabled =>
        _mint.IsAvailable
        && _settings.Get(Source, KillSwitchKey, true);

    public int MintAttempts => _mintAttempts;

    public int MintSuccesses => _mintSuccesses;

    public async Task<string?> TryMintAsync(string challengeUrl, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
        {
            return null;
        }

        // Fresh token wins without touching the engine: the whole point of the bootstrap is that a
        // mint is expensive and a challenge is cheap to answer from cache.
        var cached = Volatile.Read(ref _cachedToken);
        if (cached is { Length: > 0 }
            && (DateTimeOffset.UtcNow - _cachedAt).TotalSeconds < TokenTtlSeconds)
        {
            return cached;
        }

        // Single-flight: concurrent 202s on different projects must not open several engines.
        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            return null;
        }

        try
        {
            cached = Volatile.Read(ref _cachedToken);
            if (cached is { Length: > 0 }
                && (DateTimeOffset.UtcNow - _cachedAt).TotalSeconds < TokenTtlSeconds)
            {
                return cached;
            }

            _mintAttempts++;
            var minted = await _mint.MintAsync(
                challengeUrl, TokenCookie, MostaqlSource.Instance.UserAgent, cancellationToken);
            if (string.IsNullOrWhiteSpace(minted))
            {
                return null;
            }

            _mintSuccesses++;
            _cachedToken = minted;
            _cachedAt = DateTimeOffset.UtcNow;
            // The value itself is secret material: the counter is reportable, the token never is.
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
                "Mostaql.WafBootstrap", "OK", new { attempts = _mintAttempts, successes = _mintSuccesses });
            return minted;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
                "Mostaql.WafBootstrap", "E", new { error = ex.GetType().Name });
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A 202 after a cached token means the token aged out, not that the site changed: drop it and let the next call re-mint.</summary>
    public void Invalidate()
    {
        _cachedToken = null;
        _cachedAt = DateTimeOffset.MinValue;
    }
}

/// <summary>
/// The honest default: no JS-capable engine is wired on this platform yet, so nothing is minted and
/// nothing is claimed. Replacing it is one module-side registration, and until then the fetcher's
/// typed <c>WafChallenge</c> error is the truth the user sees.
/// </summary>
public sealed class UnavailableTokenMint : ITokenMint
{
    public bool IsAvailable => false;

    public Task<string?> MintAsync(string url, string cookieName, string userAgent, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);
}
