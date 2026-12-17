using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Mobile no-op implementation of <see cref="IStartupService"/>; auto-launch registration is a desktop-only concept.
/// </summary>
public sealed class MobileNullStartupService : IStartupService
{
    /// <inheritdoc />
    public PlainBool IsSupported => PlainBool.False;

    /// <inheritdoc />
    public PlainBool IsStartupEnabled => PlainBool.False;

    /// <inheritdoc />
    public PlainBool SetStartup(PlainBool enable) => PlainBool.False;

    /// <inheritdoc />
    public PlainBool SetStartupEnabled(PlainBool enable) => PlainBool.False;
}
