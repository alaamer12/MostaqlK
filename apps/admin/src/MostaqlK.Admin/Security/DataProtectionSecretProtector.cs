using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Security;

public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("MostaqlK.Admin.SourceSecrets.v1");
    }

    public PlainBool IsHardwareBacked => PlainBool.False;

    public NonEmptyString Protect(NonEmptyString plaintext) =>
        NonEmptyString.From(PlainString.From(_protector.Protect(plaintext.Value)));

    public PlainString? TryUnprotect(PlainString? cipherBase64)
    {
        if (cipherBase64 is null || string.IsNullOrWhiteSpace(cipherBase64.Value.Value))
        {
            return null;
        }

        try
        {
            return PlainString.From(_protector.Unprotect(cipherBase64.Value.Value));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
