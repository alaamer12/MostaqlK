using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// <see cref="IExportService"/> fake that always succeeds with a tiny fixture CSV
/// (<c>fixture.csv</c>, <c>text/csv</c>).
/// </summary>
public sealed class FakeExportService : IExportService
{
    public Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ExportFile>.Ok(new ExportFile(
            "test"u8.ToArray(),
            NonEmptyString.From(PlainString.From("fixture.csv")),
            NonEmptyString.From(PlainString.From("text/csv")))));
}
