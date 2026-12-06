using System.Text.Json;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;

namespace MostaqlK.Admin.Services;

internal sealed class E2EFixtureDashboardQueryService(string fixturePath) : IDashboardQueryService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Lazy<IReadOnlyDictionary<string, QueryEnvelope<DashboardPayload>>> _pages = new(() =>
    {
        var json = File.ReadAllText(fixturePath);
        return JsonSerializer.Deserialize<Dictionary<string, QueryEnvelope<DashboardPayload>>>(json, SerializerOptions)
            ?? throw new InvalidDataException("The E2E dashboard fixture is empty.");
    });

    public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
        DashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_pages.Value.TryGetValue(query.Page, out var envelope))
        {
            return Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Err(new DomainError(
                "analytics.fixture_missing",
                "The E2E dashboard fixture is missing a page.",
                $"The isolated E2E fixture does not contain '{query.Page}'.")));
        }

        if (!string.Equals(envelope.Status, "stale", StringComparison.OrdinalIgnoreCase))
        {
            envelope = envelope with { AsOfUtc = DateTimeOffset.UtcNow - envelope.ProjectionLag };
        }

        return Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(envelope));
    }
}
