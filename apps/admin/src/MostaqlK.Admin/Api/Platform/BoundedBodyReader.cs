using System.Text;
using MostaqlK.Infrastructure.Buffers;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Shared bounded request-body reader for Platform API mutations. Replaces
/// unbounded <c>ReadToEndAsync</c>/<c>ReadFromJsonAsync</c> buffering: bodies over
/// <see cref="MaxBodyBytes"/> are refused with 413 API-011 before the payload is
/// materialized. The body is buffered and rewound so downstream handlers and the
/// idempotency fingerprint can re-read it.
/// </summary>
public static class BoundedBodyReader
{
    /// <summary>
    /// Cap for Platform API JSON mutation bodies — generous headroom over flag PATCHes,
    /// kill-switch overrides, and saved-query registrations, far below Kestrel's ceiling.
    /// </summary>
    public const int MaxBodyBytes = 256 * 1024;

    public enum Status
    {
        Ok,
        TooLarge,
    }

    public readonly record struct Result(Status Status, string? Text)
    {
        public bool Ok => Status == Status.Ok;
    }

    /// <summary>
    /// Reads the request body as text, enforcing <see cref="MaxBodyBytes"/>. On success the
    /// body position is reset to 0 (via <c>EnableBuffering</c>) so later readers — endpoint
    /// handlers, the idempotency fingerprint — see the full payload. On overflow a 413
    /// problem has already been written and <see cref="Result.Ok"/> is false.
    /// </summary>
    public static async Task<Result> ReadAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Request.ContentLength is > MaxBodyBytes)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PayloadTooLarge())
                .ConfigureAwait(false);
            return new Result(Status.TooLarge, null);
        }

        http.Request.EnableBuffering();
        byte[] bytes;
        await using (var buffer = PooledStreamFactory.GetStream("bounded-body-read"))
        {
            var chunk = new byte[8192];
            int read;
            long total = 0;
            while ((read = await http.Request.Body
                       .ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxBodyBytes)
                {
                    await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PayloadTooLarge())
                        .ConfigureAwait(false);
                    return new Result(Status.TooLarge, null);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            bytes = buffer.ToArray();
        }

        http.Request.Body.Position = 0;
        // StreamReader preserves the previous ReadToEndAsync semantics (UTF-8 BOM strip).
        await using var decodedStream = PooledStreamFactory.GetStream(bytes, "bounded-body-decode");
        using var decoder = new StreamReader(
            decodedStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await decoder.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        return new Result(Status.Ok, text);
    }
}
