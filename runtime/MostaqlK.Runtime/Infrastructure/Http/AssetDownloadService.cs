using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

public enum AttachmentStatus
{
    ReadyUrl,
    Downloaded,
    ManualDownloadRequired,
    AuthFailed,
}

public sealed record AttachmentResolution(
    AttachmentStatus Status,
    HttpUrl? Url,
    FilePathBrand? LocalPath,
    DiagnosticMessage? Message);

public sealed class AssetDownloadOptions
{
    public PositiveLong MaxBytes { get; init; } = PositiveLong.From(PlainLong.From(25L * 1024 * 1024));
    public NonNegativeInt MaxRedirects { get; init; } = NonNegativeInt.From(PlainInt.From(3));
    public FilePathBrand? AttachmentDirectory { get; init; }
}

public sealed class AssetDownloadService
{
    private const int BufferSize = 81920;
    private const int HtmlSniffLength = 512;

    private readonly IHttpClientPolicyFactory _httpClients;
    private readonly SourceRegistry _registry;
    private readonly ICookieJarProvider _cookieJars;
    private readonly SourceReadiness _readiness;
    private readonly AssetDownloadOptions _options;
    private readonly SourceTransportPipeline? _transportPipeline;

    public AssetDownloadService(
        IHttpClientPolicyFactory httpClients,
        SourceRegistry registry,
        ICookieJarProvider cookieJars,
        SourceReadiness readiness,
        AssetDownloadOptions? options = null,
        SourceTransportPipeline? transportPipeline = null)
    {
        _httpClients = httpClients;
        _registry = registry;
        _cookieJars = cookieJars;
        _readiness = readiness;
        _options = options ?? new AssetDownloadOptions();
        _transportPipeline = transportPipeline;
    }

    public Task<AttachmentResolution> ResolveAsync(SourceId source, Asset asset, CancellationToken cancellationToken = default)
        => ResolveCoreAsync(source, asset, rateLimiter: null, cancellationToken);

    public Task<AttachmentResolution> ResolveAsync(
        SourceId source,
        Asset asset,
        TokenBucketRateLimiter rateLimiter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rateLimiter);
        return ResolveCoreAsync(source, asset, rateLimiter, cancellationToken);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Unsafe URLs and auth/network failures surfaced as AttachmentResolution")]
    private async Task<AttachmentResolution> ResolveCoreAsync(
        SourceId source,
        Asset asset,
        TokenBucketRateLimiter? rateLimiter,
        CancellationToken cancellationToken)
    {
        await _readiness.WaitAsync(cancellationToken).ConfigureAwait(false);
        var descriptor = _registry.Get(source);
        var targetUrl = asset.RawUrl?.Value ?? asset.Url?.ToString();
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var initialUri) || !IsApprovedUri(descriptor, initialUri))
        {
            return Rejected(asset, "The attachment URL is not an approved HTTP(S) URL for this source.");
        }

        var initialIsHttps = IsHttps(initialUri);
        if (asset.RequiresAuth.Value && !initialIsHttps)
        {
            return Rejected(asset, "Authenticated attachments require HTTPS.");
        }

        SecretCookie? cookieHeader = null;
        if (initialIsHttps)
        {
            var cookieJar = _cookieJars.For(source);
            cookieHeader = cookieJar.Load();
            InteractionLogger.Mark(PlainString.From("AssetDownloadService.CookieSource"), PlainString.From("A"), new { Source = cookieJar.LastSource?.Value, HasCookie = cookieHeader is not null });
        }

        if (asset.RequiresAuth.Value && cookieHeader is null)
        {
            return new AttachmentResolution(
                AttachmentStatus.ManualDownloadRequired,
                null,
                null,
                DiagnosticMessage.From(PlainString.From(
                    $"'{asset.FileName}' requires a logged-in {descriptor.DisplayNameAr} session on {descriptor.Domain}. " +
                    "No session cookie is configured, so it was not fetched. " +
                    $"Open this link in your own logged-in browser: {initialUri}")));
        }

        if (_transportPipeline is not null)
        {
            return await ResolveViaPipelineAsync(
                descriptor, asset, initialUri, cookieHeader, rateLimiter, cancellationToken).ConfigureAwait(false);
        }

        using var httpClient = _httpClients.Create(descriptor, new SourceHttpClientOptions(
            AllowAutoRedirect: PlainBool.False,
            RejectPrivateDestinations: PlainBool.True,
            Timeout: TimeSpan.FromSeconds(30)));
        var executor = new SourceHttpRequestExecutor(
            httpClient,
            descriptor,
            _httpClients,
            cookieHeader,
            _options.MaxRedirects,
            rateLimiter is null ? null : cancellation => rateLimiter.WaitForTokenAsync(cancellation),
            HttpVersion.Version11,
            HttpVersionPolicy.RequestVersionExact,
            // Attachment bytes may live on the source's declared CDN hosts
            // (AttachmentContentHosts); page fetches never pass this predicate, so their
            // approval stays same-site only.
            uri => descriptor.AttachmentContentHosts.Any(host =>
                string.Equals(uri.Host, host.ToString(), StringComparison.OrdinalIgnoreCase)));

        try
        {
            using var response = await executor.SendAsync(
                HttpUrl.From(PlainString.From(initialUri.AbsoluteUri)), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Failed(asset, initialUri, $"The attachment server returned HTTP {(int)response.StatusCode}.");
            }

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > _options.MaxBytes.Value)
            {
                return Rejected(asset, $"The attachment exceeds the {_options.MaxBytes.Value:N0}-byte download limit.");
            }

            return await SaveAsync(asset, response, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NonPublicDestinationException)
        {
            return Rejected(asset, "The attachment destination resolves to a private, loopback, or link-local address.");
        }
        catch (SourceHttpRequestException ex) when (ex.IsSecurityViolation.Value)
        {
            return Rejected(asset, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return Failed(asset, initialUri, $"The attachment download failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Pipeline path: the download rides the same Ladder-A security/budget/rate-gate boundary
    /// and pooled <see cref="RequestsTransportPlugin"/> client as page fetches — no per-call
    /// <see cref="SocketsHttpHandler"/> allocation, SSRF re-validation on every redirect hop,
    /// and the source's declared transport tier (including <c>Auto</c> escalation) applies.
    /// The body arrives bounded by <see cref="AssetDownloadOptions.MaxBytes"/>.
    /// </summary>
    private async Task<AttachmentResolution> ResolveViaPipelineAsync(
        ISourceDescriptor descriptor,
        Asset asset,
        Uri initialUri,
        SecretCookie? cookieHeader,
        TokenBucketRateLimiter? rateLimiter,
        CancellationToken cancellationToken)
    {
        if (rateLimiter is not null)
        {
            await rateLimiter.WaitForTokenAsync(cancellationToken).ConfigureAwait(false);
        }

        var headers = new List<KeyValuePair<string, string>>();
        if (cookieHeader is { } secretCookie && IsHttps(initialUri))
        {
            headers.Add(new KeyValuePair<string, string>(
                "Cookie", secretCookie.ExposeSecretForBoundary().Value));
        }

        var sendRequest = new TransportSendRequest(
            HttpMethod.Get,
            initialUri,
            headers,
            null,
            TimeSpan.FromSeconds(30),
            PositiveLong.From(PlainLong.From(_options.MaxBytes.Value)));

        var outcome = await _transportPipeline!.SendAsync(
            descriptor,
            sendRequest,
            new TransportSendOptions(
                DeadlineBudgetMs.From(PlainInt.From(30_000)),
                TransportCostUnits.From(PlainInt.From(10)),
                NonNegativeInt.From(PlainInt.From(8)),
                PlainBool.True,
                // Attachment bytes may live on the source's declared CDN hosts
                // (AttachmentContentHosts); page fetches never pass this predicate.
                uri => descriptor.AttachmentContentHosts.Any(host =>
                    string.Equals(uri.Host, host.ToString(), StringComparison.OrdinalIgnoreCase))),
            cancellationToken).ConfigureAwait(false);

        if (outcome is TransportAttemptOutcome.Won won)
        {
            var contentType = won.Response.Headers
                .FirstOrDefault(pair => string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                .Value;
            return await SaveBytesAsync(asset, won.Response.Body, contentType, cancellationToken).ConfigureAwait(false);
        }

        var error = ((TransportAttemptOutcome.Exhausted)outcome).LastError;
        return string.Equals(error.Code.Value, "TR-007", StringComparison.Ordinal)
            ? Rejected(asset, error.InternalMessage.Value)
            : Failed(asset, initialUri, error.InternalMessage.Value);
    }

    private async Task<AttachmentResolution> SaveBytesAsync(
        Asset asset,
        byte[] body,
        string? contentType,
        CancellationToken cancellationToken)
    {
        var (_, localPath, tempPath, rejected) = PrepareDestination(asset);
        if (rejected is not null)
        {
            return rejected;
        }

        try
        {
            await File.WriteAllBytesAsync(tempPath, body, cancellationToken).ConfigureAwait(false);

            var headLength = Math.Min(body.Length, HtmlSniffLength);
            if (LooksLikeHtml(body, headLength)
                || (contentType?.Contains("html", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                return new AttachmentResolution(
                    AttachmentStatus.AuthFailed,
                    null,
                    null,
                    DiagnosticMessage.From(PlainString.From(
                        $"The configured session was not accepted for '{asset.FileName}'; an HTML page was returned instead of a file.")));
            }

            File.Move(tempPath, localPath, overwrite: true);
            return new AttachmentResolution(AttachmentStatus.Downloaded, null, FilePathBrand.From(PlainString.From(localPath)), null);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort: temp file may already be gone */ }
            }
        }
    }

    private (string Directory, string LocalPath, string TempPath, AttachmentResolution? Rejected) PrepareDestination(Asset asset)
    {
        var destinationDirectory = Path.GetFullPath(_options.AttachmentDirectory?.Primitive.Value
            ?? throw new InvalidOperationException("An attachment directory must be configured before downloading files."));
        Directory.CreateDirectory(destinationDirectory);
        var fileName = SanitizeFileName(asset.FileName).Value;
        var localPath = Path.Combine(destinationDirectory, fileName);
        var rootPrefix = destinationDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? destinationDirectory
            : destinationDirectory + Path.DirectorySeparatorChar;
        var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Path.GetFullPath(localPath).StartsWith(rootPrefix, comparison))
        {
            return (destinationDirectory, localPath, string.Empty,
                Rejected(asset, "The attachment filename could not be confined to the attachment directory."));
        }

        return (destinationDirectory, localPath,
            Path.Combine(destinationDirectory, $".{Guid.NewGuid():N}.part"), null);
    }

    private async Task<AttachmentResolution> SaveAsync(
        Asset asset,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var destinationDirectory = Path.GetFullPath(_options.AttachmentDirectory?.Primitive.Value
            ?? throw new InvalidOperationException("An attachment directory must be configured before downloading files."));
        Directory.CreateDirectory(destinationDirectory);
        var fileName = SanitizeFileName(asset.FileName).Value;
        var localPath = Path.Combine(destinationDirectory, fileName);
        var rootPrefix = destinationDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? destinationDirectory
            : destinationDirectory + Path.DirectorySeparatorChar;
        var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Path.GetFullPath(localPath).StartsWith(rootPrefix, comparison))
        {
            return Rejected(asset, "The attachment filename could not be confined to the attachment directory.");
        }

        var tempPath = Path.Combine(destinationDirectory, $".{Guid.NewGuid():N}.part");
        var head = new byte[HtmlSniffLength];
        var headLength = 0;
        long totalBytes = 0;
        try
        {
            var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous);
            await using (output.ConfigureAwait(false))
            {
                var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (input.ConfigureAwait(false))
                {
                    var buffer = new byte[BufferSize];
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        totalBytes += read;
                        if (totalBytes > _options.MaxBytes.Value)
                        {
                            return Rejected(asset, $"The attachment exceeds the {_options.MaxBytes.Value:N0}-byte download limit.");
                        }

                        var sniff = Math.Min(read, HtmlSniffLength - headLength);
                        if (sniff > 0)
                        {
                            Buffer.BlockCopy(buffer, 0, head, headLength, sniff);
                            headLength += sniff;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            if (LooksLikeHtml(head, headLength)
                || (response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                return new AttachmentResolution(
                    AttachmentStatus.AuthFailed,
                    null,
                    null,
                    DiagnosticMessage.From(PlainString.From(
                        $"The configured session was not accepted for '{asset.FileName}'; an HTML page was returned instead of a file.")));
            }

            File.Move(tempPath, localPath, overwrite: true);
            tempPath = string.Empty;
            return new AttachmentResolution(AttachmentStatus.Downloaded, null, FilePathBrand.From(PlainString.From(localPath)), null);
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort: temp file may already be gone */ }
            }
        }
    }

    private static AttachmentResolution Rejected(Asset asset, string message) => new(
        AttachmentStatus.ManualDownloadRequired,
        null,
        null,
        DiagnosticMessage.From(PlainString.From($"'{asset.FileName}' was not downloaded automatically. {message}")));

    private static AttachmentResolution Failed(Asset asset, Uri approvedUri, string message) => new(
        asset.RequiresAuth.Value ? AttachmentStatus.AuthFailed : AttachmentStatus.ManualDownloadRequired,
        asset.RequiresAuth.Value ? null : HttpUrl.From(PlainString.From(approvedUri.ToString())),
        null,
        DiagnosticMessage.From(PlainString.From($"'{asset.FileName}': {message}")));

    private static bool IsApprovedUri(ISourceDescriptor descriptor, Uri uri)
    {
        if (!HttpUrl.TryFrom(PlainString.From(uri.AbsoluteUri), out var httpUrl))
        {
            return false;
        }

        // Same-site is always approved; a descriptor may additionally declare exact CDN
        // asset hosts (AttachmentContentHosts) — e.g. nafezly's Spaces bucket — without
        // widening page-fetch or redirect approval, which stays same-site only.
        return descriptor.IsSameSiteUrl(httpUrl).Value
            || descriptor.AttachmentContentHosts.Any(host =>
                string.Equals(uri.Host, host.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHttps(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeHtml(byte[] head, int length)
    {
        var text = Encoding.ASCII.GetString(head, 0, length);
        return text.Contains("<!DOCTYPE HTML", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<HTML", StringComparison.OrdinalIgnoreCase);
    }

    public static NonEmptyString SanitizeFileName(PlainString fileName)
    {
        var raw = string.IsNullOrWhiteSpace(fileName.Value) ? "attachment" : fileName.Value.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Select(character => character == '/' || character == '\\' || invalid.Contains(character) ? '_' : character).ToArray();
        var sanitized = new string(chars).Trim('.', ' ');
        if (sanitized.Length == 0)
        {
            sanitized = "attachment";
        }

        if (sanitized.Length > 128)
        {
            sanitized = sanitized[..128];
        }

        var stem = Path.GetFileNameWithoutExtension(sanitized);
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && stem[3] is >= '1' and <= '9'))
        {
            sanitized = "_" + sanitized;
        }

        return NonEmptyString.From(PlainString.From(sanitized));
    }
}
