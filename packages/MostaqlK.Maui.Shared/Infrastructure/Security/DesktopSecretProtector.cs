using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Security;

public sealed class DesktopSecretProtector : ISecretProtector
{
    public PlainBool IsHardwareBacked => SecretProtector.IsHardwareBacked;
    public NonEmptyString Protect(NonEmptyString plaintext) => SecretProtector.Protect(plaintext);
    public PlainString? TryUnprotect(PlainString? cipherBase64) => SecretProtector.TryUnprotect(cipherBase64);
}
