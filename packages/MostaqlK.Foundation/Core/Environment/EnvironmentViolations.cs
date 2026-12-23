namespace MostaqlK.Core.Environment;

/// <summary>
/// Violation codes for environment configuration failures — one code per
/// distinct failure class so diagnostics can name the cause and remedy.
/// Boot misconfiguration is non-retryable; messages never echo secret values.
/// </summary>
public static class EnvironmentViolationCodes
{
    /// <summary>A required-in-mode variable is unset or empty.</summary>
    public const string MissingVariable = "ENV-001";

    /// <summary>A value failed its declared schema/type/range.</summary>
    public const string MalformedValue = "ENV-002";

    /// <summary>The mode variable held an unrecognized value.</summary>
    public const string InvalidMode = "ENV-003";

    /// <summary>A value is forbidden in the active mode (e.g. loopback upstream in production).</summary>
    public const string ForbiddenInMode = "ENV-004";

    /// <summary>A variable was read on a surface/prefix that does not own it.</summary>
    public const string WrongExposure = "ENV-005";

    /// <summary>A secret fell below its minimum strength.</summary>
    public const string WeakSecret = "ENV-006";
}

/// <summary>
/// Boot-time environment configuration failure. Carries the violation code
/// and names the offending variable — never its value when the variable is
/// a secret.
/// </summary>
#pragma warning disable RCS1194 // sealed violation exception: a code is mandatory, standard message-only ctors would weaken the contract
public sealed class EnvironmentConfigException : InvalidOperationException
{
    /// <summary>Creates the exception for a violation.</summary>
    public EnvironmentConfigException(string code, string message)
        : base($"[{code}] {message}")
    {
        Code = code;
    }

    /// <summary>The <see cref="EnvironmentViolationCodes"/> value.</summary>
    public string Code { get; }

    /// <summary>
    /// Single construction site for boot violations (error-factory convention:
    /// callers name the code and message, this class owns the exception shape).
    /// </summary>
    public static EnvironmentConfigException Create(string code, string message) => new(code, message);
}
#pragma warning restore RCS1194
