using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// Null Object for <see cref="IMobileBackgroundPollController"/> on hosts with no OS background
/// track (tests, unsupported targets). Reports an all-false capability matrix and every mutating
/// call is a safe no-op success — never a fail-open background wake.
/// </summary>
public sealed class NoOpBackgroundPollController : IMobileBackgroundPollController
{
    /// <inheritdoc />
    public MobileBackgroundMode ActiveMode => MobileBackgroundMode.StoreCompliant;

    /// <inheritdoc />
    public MobileBackgroundCapabilities Capabilities { get; } = new(
        SupportsPersistentService: PlainBool.False,
        SupportsBatteryExemption: PlainBool.False,
        SupportsModeSwitching: PlainBool.False);

    /// <inheritdoc />
    public PlainBool IsBatteryOptimizationIgnored => PlainBool.True;

    /// <inheritdoc />
    public PlainBool IsUserStopped => PlainBool.True;

    /// <inheritdoc />
    public Result<PlainBool> SetMode(MobileBackgroundMode mode) => Result<PlainBool>.Ok(PlainBool.False);

    /// <inheritdoc />
    public Result<PlainBool> EnsureSynced() => Result<PlainBool>.Ok(PlainBool.False);

    /// <inheritdoc />
    public Result<PlainBool> Stop() => Result<PlainBool>.Ok(PlainBool.True);

    /// <inheritdoc />
    public Task<Result<PlainBool>> RequestBatteryOptimizationExemptionAsync() =>
        Task.FromResult(Result<PlainBool>.Ok(PlainBool.False));
}
