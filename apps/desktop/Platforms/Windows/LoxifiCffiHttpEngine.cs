using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using Loxifi.CurlImpersonate;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Buffers;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Windows;

/// <summary>
/// Desktop Windows host <see cref="ICffiHttpEngine"/> adapter over
/// <c>Loxifi.CurlImpersonate</c> — the spike-locked engine from ADR
/// transport-tiers-plugin §4. One <see cref="CurlClient"/> is cached per
/// <see cref="ImpersonationProfile"/>; every exchange still flows through the
/// pipeline's Ladder-A guards, so this adapter performs a single request with
/// redirects disabled and a bounded body read — nothing else.
/// <para>
/// <see cref="IsAvailable"/> probes for the native library the package's
/// <c>.targets</c> drops under <c>runtimes/win-x64/native/</c> so a publish that
/// lost the RID asset degrades to TR-003/TR-004 instead of a first-request crash.
/// The Windows installer/package step must ship those loose files beside the
/// exe (ADR §4 caveat — they are not self-extracted from the single-file bundle).
/// </para>
/// </summary>
public sealed class LoxifiCffiHttpEngine : ICffiHttpEngine
{
    private static readonly IReadOnlyList<ImpersonationProfile> Profiles =
        (ImpersonationProfile[])
        [
            ImpersonationProfile.ChromeLatest,
            ImpersonationProfile.Chrome131,
            ImpersonationProfile.SafariIos,
        ];

    private static readonly IReadOnlyDictionary<ImpersonationProfile, BrowserProfile> ProfileMap =
        new Dictionary<ImpersonationProfile, BrowserProfile>
        {
            [ImpersonationProfile.ChromeLatest] = BrowserProfile.Chrome152,
            [ImpersonationProfile.Chrome131] = BrowserProfile.Chrome131,
            [ImpersonationProfile.SafariIos] = BrowserProfile.Safari270Ios,
        };

    /// <summary>
    /// Candidate locations the package's <c>.targets</c> and its
    /// <c>NativeLibraryResolver</c> use: RID folders under <c>runtimes/</c> plus flat
    /// single-file layouts, filtered to the current OS/architecture so stray cross-OS
    /// NuGet binaries cannot fake availability.
    /// </summary>
    private static string[] GetNativeLibraryRelativePaths()
    {
        if (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            return
            [
                "runtimes/linux-x64/native/libcurl-impersonate.so",
                "runtimes/linux-x64/native/libcurl-impersonate.so.4",
                "libcurl-impersonate.so",
            ];
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            return
            [
                "runtimes/win-x64/native/libcurl-impersonate.dll",
                "libcurl-impersonate.dll",
            ];
        }

        if (OperatingSystem.IsMacOS())
        {
            return
            [
                "runtimes/osx-arm64/native/libcurl-impersonate.dylib",
                "runtimes/osx-x64/native/libcurl-impersonate.dylib",
                "libcurl-impersonate.dylib",
            ];
        }

        return [];
    }

    private readonly SemaphoreSlim _clientGate = new(1, 1);
    private readonly ConcurrentDictionary<BrowserProfile, CurlClient> _clients = new();
    private readonly PlainBool _available;

    public LoxifiCffiHttpEngine()
    {
        _available = PlainBool.From(GetNativeLibraryRelativePaths().Any(relative =>
            File.Exists(Path.Combine(AppContext.BaseDirectory, relative))));
    }

    /// <inheritdoc />
    public PlainBool IsAvailable => _available;

    /// <inheritdoc />
    public IReadOnlyList<ImpersonationProfile> SupportedProfiles => Profiles;

    /// <inheritdoc />
    public async Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        ImpersonationProfile profile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(request);

        if (!ProfileMap.TryGetValue(profile, out var browserProfile))
        {
            return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(
                new InvalidOperationException($"Impersonation profile '{profile}' is not served by this engine."),
                descriptor.DisplayNameLatin));
        }

        if (!_available.Value)
        {
            return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(
                new InvalidOperationException("The native curl-impersonate library is not present in the application directory."),
                descriptor.DisplayNameLatin));
        }

        try
        {
            var client = await GetClientAsync(browserProfile, cancellationToken).ConfigureAwait(false);
            if (client is null)
            {
                return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(
                    new InvalidOperationException("The native curl-impersonate library failed to initialize."),
                    descriptor.DisplayNameLatin));
            }

            using var message = new HttpRequestMessage(request.Method, request.Url);
            if (request.Body is { Length: > 0 } body)
            {
                message.Content = new ByteArrayContent(body);
            }

            foreach (var header in request.Headers)
            {
                // TryAddWithoutValidation preserves cookie/header values verbatim — the pipeline's
                // Cookie header must reach curl untouched. Content headers route to Content.Headers.
                if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value))
                {
                    message.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(request.Timeout);
            using var response = await client.SendAsync(message, timeoutCts.Token).ConfigureAwait(false);

            var headers = response.Headers
                .SelectMany(pair => pair.Value.Select(value => new KeyValuePair<string, string>(pair.Key, value)))
                .Concat(response.Content.Headers
                    .SelectMany(pair => pair.Value.Select(value => new KeyValuePair<string, string>(pair.Key, value))))
                .ToArray();

            if (response.Content.Headers.ContentLength is { } declared && declared > request.MaxBodyBytes.Value)
            {
                return Result<TransportSendResponse>.Err(TransportErrors.ResponseTooLarge(
                    HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                    ByteSize.From(PlainLong.From(declared))));
            }

            var payload = await ReadBoundedAsync(response, request.Url, request.MaxBodyBytes, timeoutCts.Token)
                .ConfigureAwait(false);
            if (payload.IsError.Value)
            {
                return Result<TransportSendResponse>.Err(payload.Error);
            }

            return Result<TransportSendResponse>.Ok(new TransportSendResponse(
                HttpStatusCodeValue.From(PlainInt.From((int)response.StatusCode)),
                headers,
                payload.Value));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<TransportSendResponse>.Err(HttpErrors.Timeout(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                new TimeoutException($"Impersonated request to '{request.Url}' exceeded {request.Timeout.TotalSeconds}s."),
                descriptor.DisplayNameLatin));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<TransportSendResponse>.Err(TransportErrors.CffiEngineFailure(ex, descriptor.DisplayNameLatin));
        }
    }

    private async Task<CurlClient?> GetClientAsync(BrowserProfile profile, CancellationToken cancellationToken)
    {
        if (_clients.TryGetValue(profile, out var existing))
        {
            return existing;
        }

        await _clientGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_clients.TryGetValue(profile, out existing))
            {
                return existing;
            }

            var client = new CurlClient(profile)
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                Timeout = TimeSpan.FromSeconds(60),
            };
            _clients[profile] = client;
            return client;
        }
        finally
        {
            _clientGate.Release();
        }
    }

    /// <summary>Reads the body with the engine-owned byte cap; overflow is TR-008, never a silent truncation.</summary>
    private static async Task<Result<byte[]>> ReadBoundedAsync(
        HttpResponseMessage response, Uri requestUrl, PositiveLong maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = PooledStreamFactory.GetStream("loxifi.desktop");
        var chunk = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes.Value)
            {
                return Result<byte[]>.Err(TransportErrors.ResponseTooLarge(
                    HttpUrl.From(PlainString.From(requestUrl.AbsoluteUri)),
                    ByteSize.From(PlainLong.From(total))));
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return Result<byte[]>.Ok(buffer.ToArray());
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _clients.Clear();
        _clientGate.Dispose();
        await ValueTask.CompletedTask.ConfigureAwait(false);
    }
}
