namespace MostaqlK.Infrastructure.Security;

public interface ISecretProtector
{
    public bool IsHardwareBacked { get; }
    public string Protect(string plaintext);
    public string? TryUnprotect(string? cipherBase64);
}
