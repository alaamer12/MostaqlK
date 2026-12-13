using System.Text;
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
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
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
