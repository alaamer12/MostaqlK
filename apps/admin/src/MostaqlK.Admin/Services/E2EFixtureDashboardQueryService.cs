using System.Text.Json;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Services;

internal sealed class E2EFixtureDashboardQueryService(FilePathBrand fixturePath) : IDashboardQueryService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Lazy<IReadOnlyDictionary<string, QueryEnvelope<DashboardPayload>>> _pages = new(() =>
    {
        var json = File.ReadAllText(fixturePath.Primitive.Value);
        return JsonSerializer.Deserialize<Dictionary<string, QueryEnvelope<DashboardPayload>>>(json, SerializerOptions)
            ?? throw new InvalidDataException("The E2E dashboard fixture is empty.");
    });

    [ErrorOutcome(ErrorOutcome.Handled, Label = "missing fixture page returns a structured DomainError via Result")]
    public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
        DashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_pages.Value.TryGetValue(query.Page.ToString(), out var envelope))
        {
            return Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("analytics.fixture_missing")),
                NonEmptyString.From(PlainString.From("The E2E dashboard fixture is missing a page.")),
                NonEmptyString.From(PlainString.From($"The isolated E2E fixture does not contain '{query.Page}'.")))));
        }

        if (envelope.Status != EnvelopeStatus.Stale)
        {
            envelope = envelope with
            {
                AsOfUtc = UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow - envelope.ProjectionLag)),
            };
        }

        return Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(envelope));
    }
}
