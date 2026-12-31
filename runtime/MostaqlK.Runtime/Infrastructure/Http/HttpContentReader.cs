using System.Buffers;
using System.Text;
using MostaqlK.Infrastructure.Buffers;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

public static class HttpContentLimits
{
    public static readonly PositiveLong MaximumHtmlBytes = PositiveLong.From(PlainLong.From(8L * 1024 * 1024));
}

public static class HttpContentReader
{
    // boundary: byte[] is a binary HTTP payload.
    public static async Task<byte[]> ReadLimitedBytesAsync(
        HttpResponseMessage response,
        PositiveLong maximumBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maximumBytes.Value)
        {
            throw new HttpRequestException($"Response content exceeds the {maximumBytes.Value}-byte limit.");
        }

        using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = PooledStreamFactory.GetStream("http.content.read");
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maximumBytes.Value)
                {
                    throw new HttpRequestException($"Response content exceeds the {maximumBytes.Value}-byte limit.");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static async Task<PlainString> ReadLimitedHtmlAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        var bytes = await ReadLimitedBytesAsync(response, HttpContentLimits.MaximumHtmlBytes, cancellationToken).ConfigureAwait(false);
        var charset = response.Content.Headers.ContentType?.CharSet;
        Encoding encoding;
        try
        {
            encoding = string.IsNullOrWhiteSpace(charset)
                ? Encoding.UTF8
                : Encoding.GetEncoding(charset.Trim('"'));
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
        }

        return PlainString.From(encoding.GetString(bytes));
    }
}
