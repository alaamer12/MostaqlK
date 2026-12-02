using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using MostaqlK.Infrastructure.Security;

namespace MostaqlK.Admin.Security;

public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("MostaqlK.Admin.SourceSecrets.v1");
    }

    public bool IsHardwareBacked => false;

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string? TryUnprotect(string? cipherBase64)
    {
        if (string.IsNullOrWhiteSpace(cipherBase64))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(cipherBase64);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
