using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Security;

/// <summary>
/// Platform-backed secret encryption/decryption contract for persisted credentials.
/// </summary>
public interface ISecretProtector
{
    public PlainBool IsHardwareBacked { get; }
    public NonEmptyString Protect(NonEmptyString plaintext);
    public PlainString? TryUnprotect(PlainString? cipherBase64);
}
