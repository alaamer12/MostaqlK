using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Owns one source's session cookie: validates an uploaded cookie file, stores it encrypted in the
/// local database (<see cref="ISecretRepository"/>) under the descriptor's <c>CookieSecretKey</c>,
/// keeps the decrypted header in memory, and installs itself into that source's
/// <see cref="ICookieJar"/> so the fetcher/asset downloader pick it up without knowing where it
/// came from. Sessions stay isolated per source — a nafezly jar never sees the Mostaql header.
/// <para>
/// A cookie is what turns an attachment from a "/register" stub into a real, downloadable file URL,
/// so this is a normal (if privileged) feature rather than an optional developer aid - hence the
/// Settings upload. The plaintext never touches disk: only the DPAPI-protected blob is stored.
/// </para>
/// <para>
/// Legacy migration is seamless: if the new namespaced key is empty but the pre-namespacing row
/// (<c>descriptor.LegacyCookieSecretKey</c>) still holds a value, it is loaded, rewritten under the
/// new key, and the old row removed — so an existing user's uploaded session keeps working with no
/// visible change and no manual re-upload.
/// </para>
/// </summary>
public sealed class CookieStore
{
    private readonly ISecretRepository _secrets;
    private readonly ISourceDescriptor _descriptor;
    private readonly ICookieJar _cookieJar;
    private readonly IAuthorityBus? _authorityBus;
    private readonly TimeProvider _clock;
    private SecretCookie? _cookieHeader;

    public CookieStore(
        ISecretRepository secrets,
        ISourceDescriptor descriptor,
        ICookieJarProvider cookieJars,
        IAuthorityBus? authorityBus = null,
        TimeProvider? clock = null)
    {
        _secrets = secrets;
        _descriptor = descriptor;
        _cookieJar = cookieJars.For(descriptor.Id);
        _cookieJar.SecureProvider = () => _cookieHeader;
        _authorityBus = authorityBus;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Number of cookies currently held, or 0 when none is configured.</summary>
    public NonNegativeInt CookieCount => _cookieHeader is null
        ? NonNegativeInt.Zero
        : NonNegativeInt.From(PlainInt.From(_cookieHeader.Value.ExposeSecretForBoundary().Value.Split(';').Length));

    /// <summary>True when a session cookie is available to the pipeline right now.</summary>
    public PlainBool HasCookie => PlainBool.From(_cookieHeader is not null);

    /// <summary>True when this source's jar still accepts development cookie/env fallbacks.</summary>
    public PlainBool DevelopmentFallbacksEnabled => _cookieJar.DevelopmentFallbacksEnabled;

    /// <summary>Raised on this store whenever session cookies are saved or cleared.</summary>
    public event Action? CookiesChanged;

    /// <summary>Global notification raised whenever any source saves or clears session cookies.</summary>
    public static event Action<SourceId>? AnyCookiesChanged;

    /// <summary>When the stored cookie was last uploaded (UTC), or <c>null</c> if never.</summary>
    public UtcTimestamp? UpdatedAtUtc { get; private set; }

    /// <summary>
    /// Loads the stored cookie into memory. Called once at startup, before the pipeline begins
    /// polling, so the very first fetch is already authenticated. Rewrites a legacy-keyed session
    /// under the namespaced key the first time it is seen.
    /// </summary>
    [Core.ErrorOutcome(Core.ErrorOutcome.Handled, Label = "Secret read/migration failures logged, leave the store anonymous")]
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await _secrets.GetAsync(_descriptor.CookieSecretKey, cancellationToken).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            InteractionLogger.Failure(PlainString.From(nameof(InitializeAsync)), result.Error);
            return;
        }

        _cookieHeader = result.Value is { } raw && SecretCookie.TryFrom(raw, out var loadedCookie)
            ? loadedCookie
            : null;

        var updated = await _secrets.GetUpdatedAtAsync(_descriptor.CookieSecretKey, cancellationToken).ConfigureAwait(false);
        UpdatedAtUtc = updated.IsOk.Value ? updated.Value : null;

        // Seamless one-time migration from the pre-namespacing key.
        if (_cookieHeader is null && _descriptor.LegacyCookieSecretKey is { } legacyKey)
        {
            var legacy = await _secrets.GetAsync(legacyKey, cancellationToken).ConfigureAwait(false);
            if (legacy.IsOk.Value && legacy.Value is { } legacyRaw && SecretCookie.TryFrom(legacyRaw, out var legacyCookie))
            {
                // Capture the original upload timestamp before the rewrite resets it, then move the
                // value to the namespaced key and drop the legacy row.
                var legacyUpdated = await _secrets.GetUpdatedAtAsync(legacyKey, cancellationToken).ConfigureAwait(false);
                _cookieHeader = legacyCookie;
                UpdatedAtUtc = legacyUpdated.IsOk.Value ? legacyUpdated.Value : null;

                var rewrite = await _secrets.SetAsync(
                    _descriptor.CookieSecretKey,
                    legacyCookie.ExposeSecretForBoundary(),
                    cancellationToken).ConfigureAwait(false);
                if (rewrite.IsOk.Value)
                {
#pragma warning disable EPC13 // Best-effort legacy-key cleanup: a failed delete only leaves a stale secret entry, never corrupts state.
                    await _secrets.DeleteAsync(legacyKey, cancellationToken).ConfigureAwait(false);
#pragma warning restore EPC13
                }
            }
        }
    }

    /// <summary>
    /// Validates and stores the contents of a browser-exported cookie file, filtered to this
    /// source's domain. Returns the number of cookies stored, or an error when the file contained
    /// nothing usable or persistence failed.
    /// </summary>
    [Core.ErrorOutcome(Core.ErrorOutcome.Handled, Label = "Secret write failure logged, nothing stored")]
    public async Task<Result<NonNegativeInt>> SaveFromFileContentAsync(PlainString rawFileContent, CancellationToken cancellationToken = default)
    {
        var parsedCookie = _cookieJar.ParseForStorage(rawFileContent);
        if (parsedCookie is not { } cookie)
        {
            return Result<NonNegativeInt>.Err(new DomainError(
                Code: NonEmptyString.From(PlainString.From("COOKIE-001")),
                InternalMessage: NonEmptyString.From(PlainString.From($"No usable cookies found for source '{_descriptor.Id}'.")),
                ExternalMessage: NonEmptyString.From(PlainString.From("لم يحتوي الملف على كوكيز صالحة لهذا الموقع.")),
                FixMessage: NonEmptyString.From(PlainString.From("تصدير الكوكيز من المتصفح بعد تسجيل الدخول ثم إعادة المحاولة."))));
        }

        var result = await _secrets.SetAsync(_descriptor.CookieSecretKey, cookie.ExposeSecretForBoundary(), cancellationToken).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            InteractionLogger.Failure(PlainString.From(nameof(SaveFromFileContentAsync)), result.Error);
            return Result<NonNegativeInt>.Err(result.Error);
        }

        _cookieHeader = cookie;
        UpdatedAtUtc = UtcTimestamp.Now(_clock);
        RaiseCookiesChanged();
        return Result<NonNegativeInt>.Ok(CookieCount);
    }

    /// <summary>
    /// Forgets the stored cookie, both in memory and in the database. Memory is cleared only after
    /// the repository confirms the durable deletion, so a failed delete leaves the active session
    /// intact and can be retried without a restart.
    /// </summary>
    [Core.ErrorOutcome(Core.ErrorOutcome.Handled, Label = "Secret delete failure surfaced and memory preserved")]
    public async Task<Result<PlainBool>> ClearAsync(CancellationToken cancellationToken = default)
    {
        var result = await _secrets.DeleteAsync(_descriptor.CookieSecretKey, cancellationToken).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            InteractionLogger.Failure(PlainString.From(nameof(ClearAsync)), result.Error);
            return Result<PlainBool>.Err(result.Error);
        }

        if (!result.Value.Value)
        {
            var error = new DomainError(
                Code: NonEmptyString.From(PlainString.From("DB-004")),
                InternalMessage: NonEmptyString.From(PlainString.From($"Secret repository did not confirm deletion of cookie key '{_descriptor.CookieSecretKey}'.")),
                ExternalMessage: NonEmptyString.From(PlainString.From("The stored session could not be cleared. Retry after checking repository health.")),
                FixMessage: NonEmptyString.From(PlainString.From("Retry the clear operation after resolving secret repository availability.")));
            InteractionLogger.Failure(PlainString.From(nameof(ClearAsync)), error);
            return Result<PlainBool>.Err(error);
        }

        _cookieHeader = null;
        UpdatedAtUtc = null;
        _authorityBus?.Publish(new SessionCookiesInvalidated(_descriptor.Id));
        RaiseCookiesChanged();
        return Result<PlainBool>.Ok(PlainBool.True);
    }

    private void RaiseCookiesChanged()
    {
        try
        {
            CookiesChanged?.Invoke();
            AnyCookiesChanged?.Invoke(_descriptor.Id);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("CookieStore.CookiesChanged"), ex);
        }
    }
}
