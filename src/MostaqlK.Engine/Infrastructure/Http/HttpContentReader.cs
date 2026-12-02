using System.Net;
using System.Text;

namespace MostaqlK.Infrastructure.Http;

public static class HttpContentLimits
{
    public const long MaximumHtmlBytes = 8L * 1024 * 1024;
}

public static class HttpContentReader
{
    public static async Task<byte[]> ReadLimitedBytesAsync(
        HttpResponseMessage response,
        long maximumBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (maximumBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        }

        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maximumBytes)
        {
            throw new HttpRequestException($"Response content exceeds the {maximumBytes}-byte limit.");
        }

        using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > maximumBytes)
            {
                throw new HttpRequestException($"Response content exceeds the {maximumBytes}-byte limit.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return output.ToArray();
    }

    public static async Task<string> ReadLimitedHtmlAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        var bytes = await ReadLimitedBytesAsync(response, HttpContentLimits.MaximumHtmlBytes, cancellationToken);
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

        return encoding.GetString(bytes);
    }
}
