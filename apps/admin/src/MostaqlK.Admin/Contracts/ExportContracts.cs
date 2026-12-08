namespace MostaqlK.Admin.Contracts;

public sealed record ExportRequest(
    string Page,
    string Format,
    string? Source = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    string Cohort = "all",
    IReadOnlyDictionary<string, string>? Filters = null,
    IReadOnlyList<string>? Sources = null);

public sealed record ExportFile(
    byte[] Content,
    string FileName,
    string ContentType,
    string? OperationId = null);
