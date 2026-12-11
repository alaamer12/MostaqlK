using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Reads/writes the user's own per-source profile (v4 R2.1/R2.2). Skills and interests live as
/// structured rows (R2.1), so a factor or the query composer can consume them without parsing a
/// search string. Every operation is scoped to one source (R1.1, §1 I2/I4).
/// </summary>
public interface IUserProfileRepository
{
    public Task<Result<UserProfile?>> GetAsync(SourceId source, CancellationToken cancellationToken = default);

    /// <summary>Replace this source's profile row + its skill/interest rows atomically (the two writers converge here).</summary>
    public Task<Result<PlainBool>> UpsertAsync(UserProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Delete exactly one source's profile and tag rows; never the other source's (§1 I3).</summary>
    public Task<Result<PlainBool>> DeleteAsync(SourceId source, CancellationToken cancellationToken = default);
}
