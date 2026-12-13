using System.Collections.Concurrent;
using MostaqlK.Admin.Security;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>One recorded <see cref="IAdminAuditService"/> call. <see cref="Kind"/> is
/// <c>"interactive"</c> for <see cref="IAdminAuditService.RecordAsync"/> and
/// <c>"system"</c> for <see cref="IAdminAuditService.RecordSystemAsync"/>.</summary>
public sealed record AuditEntry(
    string Kind,
    string Action,
    string Target,
    string Outcome,
    string? ErrorCode,
    object? Payload);

/// <summary>
/// <see cref="IAdminAuditService"/> fake that records every accepted call into
/// <see cref="Entries"/> and supports failure injection: set <see cref="InteractiveFailure"/>
/// to fail every interactive record, or <see cref="AttemptFailure"/>/<see cref="SuccessFailure"/>
/// to fail only the matching outcome.
/// </summary>
public sealed class RecordingAuditService : IAdminAuditService
{
    /// <summary>All successfully recorded calls, in order.</summary>
    public ConcurrentQueue<AuditEntry> Entries { get; } = new();

    /// <summary>Formatted <c>"kind:outcome:errorCode"</c> view of <see cref="Entries"/> for
    /// assertions that only care about the outcome triple.</summary>
    public IEnumerable<PlainString> Outcomes => Entries.Select(entry =>
        PlainString.From($"{entry.Kind}:{entry.Outcome}:{entry.ErrorCode}"));

    /// <summary>When set, <see cref="IAdminAuditService.RecordAsync"/> throws this before recording.</summary>
    public Exception? InteractiveFailure { get; set; }

    /// <summary>When set, <see cref="IAdminAuditService.RecordAsync"/> throws this for outcome
    /// <c>"attempt"".</summary>
    public Exception? AttemptFailure { get; set; }

    /// <summary>When set, <see cref="IAdminAuditService.RecordAsync"/> throws this for outcome
    /// <c>"success"".</summary>
    public Exception? SuccessFailure { get; set; }

    /// <summary>When set, <see cref="IAdminAuditService.RecordSystemAsync"/> throws this before recording.</summary>
    public Exception? SystemFailure { get; set; }

    // boundary: IAdminAuditService contract is raw-string (src-owned interface)
    public Task RecordAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        if (InteractiveFailure is not null)
        {
            throw InteractiveFailure;
        }

        if (string.Equals(outcome, "attempt", StringComparison.Ordinal) && AttemptFailure is not null)
        {
            throw AttemptFailure;
        }

        if (string.Equals(outcome, "success", StringComparison.Ordinal) && SuccessFailure is not null)
        {
            throw SuccessFailure;
        }

        Entries.Enqueue(new AuditEntry("interactive", action, target, outcome, errorCode, payload));
        return Task.CompletedTask;
    }

    // boundary: IAdminAuditService contract is raw-string (src-owned interface)
    public Task RecordSystemAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        if (SystemFailure is not null)
        {
            throw SystemFailure;
        }

        Entries.Enqueue(new AuditEntry("system", action, target, outcome, errorCode, payload));
        return Task.CompletedTask;
    }
}
