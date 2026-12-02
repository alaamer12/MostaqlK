using System.Text.Json;

namespace MostaqlK.Admin.Analytics;

public sealed record AnalyticsOperationRecord(
    string OperationId,
    string Operation,
    string? Page,
    string? Format,
    string? Source,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    string Cohort,
    long Rows,
    long Bytes,
    string Outcome,
    string? ErrorCode,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    long ElapsedMilliseconds);

public sealed class AnalyticsOperationLog(string dataRoot) : IAsyncDisposable
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly string _path = Path.Combine(dataRoot, "log", "analytics-operations.jsonl");

    public async Task WriteAsync(AnalyticsOperationRecord record, CancellationToken cancellationToken = default)
    {
        var acquired = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            // Awaited gate, not a monitor: every dashboard query appends here, and holding a thread
            // through a mounted-volume write puts that latency inside the Blazor circuit.
            await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            await RotateIfNeededAsync().ConfigureAwait(false);
            var json = JsonSerializer.Serialize(record, JsonSerializerOptions.Default);
            await File.AppendAllTextAsync(_path, json + "\n", cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Audit logging must never turn a completed bounded export into a partial HTTP response.
        }
        finally
        {
            if (acquired)
            {
                _writeGate.Release();
            }
        }
    }

    private Task RotateIfNeededAsync()
    {
        var info = new FileInfo(_path);
        if (!info.Exists || info.Length < 5L * 1024 * 1024)
        {
            return Task.CompletedTask;
        }

        var first = _path + ".1";
        if (File.Exists(first))
        {
            File.Delete(first);
        }

        File.Move(_path, first);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _writeGate.Dispose();
        return ValueTask.CompletedTask;
    }
}
