using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;

namespace MostaqlK.Infrastructure.Http;

public enum AttachmentStatus
{
    ReadyUrl,
    Downloaded,
    ManualDownloadRequired,
    AuthFailed,
}

public sealed record AttachmentResolution(AttachmentStatus Status, string? Url, string? LocalPath, string? Message);

public sealed class AssetDownloadOptions
{
    public long MaxBytes { get; init; } = 25L * 1024 * 1024;
    public int MaxRedirects { get; init; } = 3;
    public string? AttachmentDirectory { get; init; }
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

    public AssetDownloadService(
        IHttpClientPolicyFactory httpClients,
        SourceRegistry registry,
        ICookieJarProvider cookieJars,
        SourceReadiness readiness,
        AssetDownloadOptions? options = null)
    {
        _httpClients = httpClients;
        _registry = registry;
        _cookieJars = cookieJars;
        _readiness = readiness;
        _options = options ?? new AssetDownloadOptions();
        if (_options.MaxBytes <= 0 || _options.MaxRedirects < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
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
        await _readiness.WaitAsync(cancellationToken);
        var descriptor = _registry.Get(source);
        var targetUrl = asset.RawUrl ?? asset.Url;
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var initialUri) || !IsApprovedUri(descriptor, initialUri))
        {
            return Rejected(asset, "The attachment URL is not an approved HTTP(S) URL for this source.");
        }

        var initialIsHttps = IsHttps(initialUri);
        if (asset.RequiresAuth && !initialIsHttps)
        {
            return Rejected(asset, "Authenticated attachments require HTTPS.");
        }

        string? cookieHeader = null;
        if (initialIsHttps)
        {
            var cookieJar = _cookieJars.For(source);
            cookieHeader = cookieJar.Load();
            InteractionLogger.Mark("AssetDownloadService.CookieSource", "A", new { Source = cookieJar.LastSource, HasCookie = !string.IsNullOrEmpty(cookieHeader) });
        }

        if (asset.RequiresAuth && string.IsNullOrWhiteSpace(cookieHeader))
        {
            return new AttachmentResolution(
                AttachmentStatus.ManualDownloadRequired,
                null,
                null,
                $"'{asset.FileName}' requires a logged-in {descriptor.DisplayNameAr} session on {descriptor.Domain}. " +
                "No session cookie is configured, so it was not fetched. " +
                $"Open this link in your own logged-in browser: {initialUri}");
        }

        using var httpClient = _httpClients.Create(descriptor, new SourceHttpClientOptions(
            AllowAutoRedirect: false,
            RejectPrivateDestinations: true,
            Timeout: TimeSpan.FromSeconds(30)));
        var executor = new SourceHttpRequestExecutor(
            httpClient,
            descriptor,
            _httpClients,
            cookieHeader,
            _options.MaxRedirects,
            rateLimiter is null ? null : cancellation => rateLimiter.WaitForTokenAsync(cancellation),
            HttpVersion.Version11,
            HttpVersionPolicy.RequestVersionExact);

        try
        {
            using var response = await executor.SendAsync(
                initialUri.ToString(), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return Failed(asset, initialUri, $"The attachment server returned HTTP {(int)response.StatusCode}.");
            }

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > _options.MaxBytes)
            {
                return Rejected(asset, $"The attachment exceeds the {_options.MaxBytes:N0}-byte download limit.");
            }

            return await SaveAsync(asset, response, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NonPublicDestinationException)
        {
            return Rejected(asset, "The attachment destination resolves to a private, loopback, or link-local address.");
        }
        catch (SourceHttpRequestException ex) when (ex.IsSecurityViolation)
        {
            return Rejected(asset, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return Failed(asset, initialUri, $"The attachment download failed: {ex.Message}");
        }
    }

    private async Task<AttachmentResolution> SaveAsync(
        Asset asset,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var destinationDirectory = Path.GetFullPath(_options.AttachmentDirectory
            ?? throw new InvalidOperationException("An attachment directory must be configured before downloading files."));
        Directory.CreateDirectory(destinationDirectory);
        var fileName = SanitizeFileName(asset.FileName);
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
            await using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > _options.MaxBytes)
                    {
                        return Rejected(asset, $"The attachment exceeds the {_options.MaxBytes:N0}-byte download limit.");
                    }

                    var sniff = Math.Min(read, HtmlSniffLength - headLength);
                    if (sniff > 0)
                    {
                        Buffer.BlockCopy(buffer, 0, head, headLength, sniff);
                        headLength += sniff;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await output.FlushAsync(cancellationToken);
            }

            if (LooksLikeHtml(head, headLength)
                || (response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                return new AttachmentResolution(
                    AttachmentStatus.AuthFailed,
                    null,
                    null,
                    $"The configured session was not accepted for '{asset.FileName}'; an HTML page was returned instead of a file.");
            }

            File.Move(tempPath, localPath, overwrite: true);
            tempPath = string.Empty;
            return new AttachmentResolution(AttachmentStatus.Downloaded, null, localPath, null);
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private static AttachmentResolution Rejected(Asset asset, string message) => new(
        AttachmentStatus.ManualDownloadRequired,
        null,
        null,
        $"'{asset.FileName}' was not downloaded automatically. {message}");

    private static AttachmentResolution Failed(Asset asset, Uri approvedUri, string message) => new(
        asset.RequiresAuth ? AttachmentStatus.AuthFailed : AttachmentStatus.ManualDownloadRequired,
        asset.RequiresAuth ? null : approvedUri.ToString(),
        null,
        $"'{asset.FileName}': {message}");

    private static bool IsApprovedUri(ISourceDescriptor descriptor, Uri uri) =>
        descriptor.IsSameSiteUrl(uri.AbsoluteUri);

    private static bool IsHttp(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

    private static bool IsHttps(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeHtml(byte[] head, int length)
    {
        var text = Encoding.ASCII.GetString(head, 0, length);
        return text.Contains("<!DOCTYPE HTML", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<HTML", StringComparison.OrdinalIgnoreCase);
    }

    public static string SanitizeFileName(string? fileName)
    {
        var raw = string.IsNullOrWhiteSpace(fileName) ? "attachment" : fileName.Trim();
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

        return sanitized;
    }
}
