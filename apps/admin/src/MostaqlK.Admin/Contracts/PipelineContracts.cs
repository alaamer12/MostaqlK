using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

public sealed record PipelineStatus(
    PlainBool IsRunning,
    PositiveInt ConfiguredWorkers,
    NonNegativeInt ActiveWorkers,
    NonNegativeInt QueueDepth,
    NonNegativeDouble RequestsPerMinute,
    UtcTimestamp? LastSuccessUtc,
    FailureCode? LastErrorCode,
    IReadOnlyList<SourcePipelineStatus> Sources);

public sealed record SourcePipelineStatus(
    SourceId Source,
    PlainBool Enabled,
    PlainBool IsPolling,
    NonNegativeInt QueueDepth,
    NonNegativeInt ActiveWorkers,
    NonNegativeDouble RequestsPerMinute,
    UtcTimestamp? LastScanUtc,
    FailureCode? LastErrorCode);

public sealed record OperationReference(
    OperationId OperationId,
    JobRunStatus Status,
    UtcTimestamp CreatedAtUtc);
