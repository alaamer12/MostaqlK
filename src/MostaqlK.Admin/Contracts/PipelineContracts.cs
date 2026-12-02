namespace MostaqlK.Admin.Contracts;

public sealed record PipelineStatus(
    bool IsRunning,
    int ConfiguredWorkers,
    int ActiveWorkers,
    int QueueDepth,
    double RequestsPerMinute,
    DateTimeOffset? LastSuccessUtc,
    string? LastErrorCode,
    IReadOnlyList<SourcePipelineStatus> Sources);

public sealed record SourcePipelineStatus(
    string Source,
    bool Enabled,
    bool IsPolling,
    int QueueDepth,
    int ActiveWorkers,
    double RequestsPerMinute,
    DateTimeOffset? LastScanUtc,
    string? LastErrorCode);

public sealed record OperationReference(string OperationId, string Status, DateTimeOffset CreatedAtUtc);
