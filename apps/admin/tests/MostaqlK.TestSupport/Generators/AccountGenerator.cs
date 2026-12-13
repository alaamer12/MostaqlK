using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// The test vocabulary for account identifiers (login names, claim names) used
/// by security throttle and audit tests. Every address lives on a reserved,
/// non-routable domain; casing/whitespace variants exist so normalization
/// assertions keep their distinct spellings of the same mailbox.
/// </summary>
public static class AccountGenerator
{
    /// <summary>Canonical admin account (<c>admin@example.com</c>).</summary>
    public static PlainString AdminEmail => PlainString.From("admin@example.com");

    /// <summary>Same mailbox as <see cref="AdminEmail"/>, fully upper-cased.</summary>
    public static PlainString AdminEmailUpper => PlainString.From("ADMIN@EXAMPLE.COM");

    /// <summary>Same mailbox as <see cref="AdminEmail"/>, padded and mixed-case.</summary>
    public static PlainString AdminEmailPaddedMixedCase => PlainString.From(" Admin@Example.com ");

    /// <summary>A distinct non-admin account (<c>first@example.com</c>).</summary>
    public static PlainString FirstUserEmail => PlainString.From("first@example.com");

    /// <summary>A second distinct non-admin account (<c>second@example.com</c>).</summary>
    public static PlainString SecondUserEmail => PlainString.From("second@example.com");
}
