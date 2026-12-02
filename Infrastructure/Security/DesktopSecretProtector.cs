namespace MostaqlK.Infrastructure.Security;

public sealed class DesktopSecretProtector : ISecretProtector
{
    public bool IsHardwareBacked => SecretProtector.IsHardwareBacked;
    public string Protect(string plaintext) => SecretProtector.Protect(plaintext);
    public string? TryUnprotect(string? cipherBase64) => SecretProtector.TryUnprotect(cipherBase64);
}
