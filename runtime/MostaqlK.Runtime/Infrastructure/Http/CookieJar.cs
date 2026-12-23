using MostaqlK.Core.Environment;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// One source's session cookie: resolves a <c>Cookie:</c> request-header value from the encrypted
/// store populated in Settings (and, in development builds only, from env vars / a repo-root
/// <c>cookies.txt</c>), filtered so a session can never be handed to a different source's request.
/// <para>
/// A cookie is what turns a project attachment from a "/register" stub into a real, downloadable
/// file URL, and the source renders anonymous visitors that stub on the <em>page</em> too - so the
/// header must attach to the page fetch as well as the file fetch.
/// </para>
/// There is one instance per registered source (see <see cref="ICookieJarProvider"/>); the
/// decrypted value itself lives in <see cref="Services.CookieStore"/>, which installs it here via
/// <see cref="SecureProvider"/>.
/// </summary>
public interface ICookieJar
{
    /// <summary>The source this jar belongs to.</summary>
    public SourceId Source { get; }

    /// <summary>Describes where <see cref="Load"/> last found its cookies (for diagnostics/logging).</summary>
    public NonEmptyString? LastSource { get; }

    /// <summary>
    /// The primary, production source: the cookie the user uploaded in Settings, held encrypted in
    /// the local database and decrypted into memory by <see cref="Services.CookieStore"/>, which
    /// installs itself here at startup for its own source. A delegate so this MAUI-free type stays
    /// usable by the parser harness (which has no database).
    /// </summary>
    public Func<SecretCookie?>? SecureProvider { get; set; }

    /// <summary>
    /// True when the env/cookie-file fallbacks are compiled in, i.e. this is a development build.
    /// The settings screen uses it to explain where a cookie came from when the user has not
    /// uploaded one.
    /// </summary>
    public PlainBool DevelopmentFallbacksEnabled { get; }

    /// <summary>True when a session cookie is currently resolvable for this source.</summary>
    public PlainBool HasCookie { get; }

    /// <summary>Number of cookies currently resolvable for this source.</summary>
    public NonNegativeInt CookieCount { get; }

    /// <summary>
    /// Resolves a cookie header, trying in order: the explicit <paramref name="explicitPath"/>,
    /// then the encrypted store (<see cref="SecureProvider"/>), and - in DEBUG builds only - the
    /// per-source env vars and a <c>cookies.txt</c> walked up from the current directory.
    /// Returns <c>null</c> when nothing usable is configured - callers treat that as "manual
    /// download required", not an error.
    /// </summary>
    public SecretCookie? Load(FilePathBrand? explicitPath = null);

    /// <summary>
    /// Parses raw cookie-file text and filters it to this source's domain, so an uploaded session
    /// never carries another site's cookies. Used by <see cref="Services.CookieStore"/> before it
    /// persists a user's upload.
    /// </summary>
    public SecretCookie? ParseForStorage(PlainString rawFileContent);
}

/// <summary>
/// Per-source <see cref="ICookieJar"/>: delegates the format parsing to the pure
/// <see cref="CookieParser"/> and adds the source's domain filter, storage provider and
/// development fallbacks. The two accepted on-disk formats, the analytics-prefix ignore list, and
/// the quote-stripping behavior all live in <see cref="CookieParser"/> unchanged.
/// </summary>
public sealed class CookieJar : ICookieJar
{
    private static readonly NonEmptyString EncryptedStoreLabel = NonEmptyString.From(PlainString.From("encrypted store"));
    private readonly ISourceDescriptor _descriptor;

    /// <summary>Generic, source-derived inline env name, e.g. <c>MOSTAQLK_COOKIE_MOSTAQL</c>.</summary>
    private string GenericInlineEnvVar => EnvironmentVariableNames.SharedCookieInline + _descriptor.Id.ToString().ToUpperInvariant();

    /// <summary>Generic, source-derived cookie-file env name, e.g. <c>MOSTAQLK_COOKIE_MOSTAQL_FILE</c>.</summary>
    private string GenericFileEnvVar => GenericInlineEnvVar + EnvironmentVariableNames.SharedCookieFileSuffix;

    public CookieJar(ISourceDescriptor descriptor)
    {
        _descriptor = descriptor;
    }

    public SourceId Source => _descriptor.Id;

    public NonEmptyString? LastSource { get; private set; }

    public Func<SecretCookie?>? SecureProvider { get; set; }

    public PlainBool DevelopmentFallbacksEnabled =>
#if DEBUG
        PlainBool.True;
#else
        PlainBool.False;
#endif

    public PlainBool HasCookie => PlainBool.From(Load() is not null);

    public NonNegativeInt CookieCount => Load() is { } cookie
        ? NonNegativeInt.From(PlainInt.From(cookie.ExposeSecretForBoundary().Value.Split(';', StringSplitOptions.RemoveEmptyEntries).Length))
        : NonNegativeInt.Zero;

    public SecretCookie? ParseForStorage(PlainString rawFileContent)
    {
        PlainString? parsed = CookieParser.ParseFile(rawFileContent, PlainString.From(_descriptor.Domain.ToString()));
        return parsed is { } cookieHeader ? SecretCookie.From(cookieHeader) : null;
    }

    public SecretCookie? Load(FilePathBrand? explicitPath = null)
    {
        LastSource = null;

        if (explicitPath is { } path && File.Exists(path.Primitive.Value))
        {
            LastSource = path.Primitive;
            return ParseForStorage(PlainString.From(File.ReadAllText(path.Primitive.Value)));
        }

        if (SecureProvider?.Invoke() is { } stored)
        {
            LastSource = EncryptedStoreLabel;
            return stored;
        }

#if DEBUG
        // Development-only conveniences, honored only when the host mode permits
        // dev shortcuts. A shipped build must never pick a session up off the
        // filesystem or the environment: in Release the only accepted source is the encrypted
        // store above (populated from Settings), so a stray plaintext `cookies.txt` next to the
        // executable cannot silently authenticate a real user's app. The primary env names are
        // derived from the source id; the descriptor's legacy names stay honored for backward
        // compatibility with the old developer workflow.
        if (!MostaqlK.Core.Environment.EnvironmentShorthands.CanUseDevShortcuts())
        {
            return null;
        }

        foreach (var name in new[] { GenericInlineEnvVar, _descriptor.LegacyCookieEnvInlineVar.Value })
        {
            var inline = MostaqlK.Core.Environment.ProcessEnvironment.Get(name);
            if (!string.IsNullOrWhiteSpace(inline))
            {
                LastSource = NonEmptyString.From(PlainString.From(name + " (dev)"));
                return ParseForStorage(PlainString.From(inline));
            }
        }

        foreach (var name in new[] { GenericFileEnvVar, _descriptor.LegacyCookieEnvFileVar.Value })
        {
            var envPath = MostaqlK.Core.Environment.ProcessEnvironment.Get(name);
            if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            {
                LastSource = NonEmptyString.From(PlainString.From(envPath + " (dev)"));
                return ParseForStorage(PlainString.From(File.ReadAllText(envPath)));
            }
        }

        var discovered = CookieParser.FindUpwards(PlainString.From("cookies.txt"));
        if (discovered is { } discoveredPath)
        {
            LastSource = NonEmptyString.From(PlainString.From(discoveredPath.Primitive.Value + " (dev)"));
            return ParseForStorage(PlainString.From(File.ReadAllText(discoveredPath.Primitive.Value)));
        }
#endif

        return null;
    }
}
