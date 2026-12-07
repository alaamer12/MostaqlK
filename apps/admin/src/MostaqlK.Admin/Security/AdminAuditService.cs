using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Admin.Security;

public interface IAdminAuditService
{
    public Task RecordAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default);

    public Task RecordSystemAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default);
}

public sealed class AdminAuditService(
    SqliteConnectionFactory connectionFactory,
    IHttpContextAccessor httpContextAccessor,
    ILogger<AdminAuditService> logger) : IAdminAuditService
{
    public async Task RecordAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext?.User?.Identity?.IsAuthenticated != true)
        {
            throw new InvalidOperationException("An authenticated administrator is required for an interactive audit record.");
        }

        var administratorId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.User.Identity.Name
            ?? throw new InvalidOperationException("The authenticated administrator has no stable identifier.");
        await WriteAsync(action, target, outcome, errorCode, payload, administratorId, httpContext.TraceIdentifier, cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordSystemAsync(
        string action,
        string target,
        string outcome,
        string? errorCode = null,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await WriteAsync(action, target, outcome, errorCode, payload, "system", Activity.Current?.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogCritical(exception, "Administrative audit write failed for {Action} on {Target}.", action, target);
        }
    }

    private async Task WriteAsync(
        string action,
        string target,
        string outcome,
        string? errorCode,
        object? payload,
        string administratorId,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var payloadJson = JsonSerializer.Serialize(new { outcome, errorCode, data = payload });
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO audit_log (id, occurred_at, administrator_id, action, target, correlation_id, payload_json)
            VALUES ($id, $occurredAt, $administratorId, $action, $target, $correlationId, $payloadJson);
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$occurredAt", CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("$administratorId", administratorId);
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$target", target);
        command.Parameters.AddWithValue("$correlationId", correlationId ?? Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$payloadJson", payloadJson);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
