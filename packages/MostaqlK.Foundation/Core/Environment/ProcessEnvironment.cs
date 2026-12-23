namespace MostaqlK.Core.Environment;

/// <summary>
/// The single raw environment-read seam for the shared .NET tier
/// (packages/, runtime/, capabilities/, sources/). Every library-tier read
/// of <c>Environment.GetEnvironmentVariable</c> routes through here so the
/// EnvironmentSeamGate can prove raw access stays in one file. Hosts may
/// substitute an injected reader for tests; the default reads the process
/// environment. Values are returned verbatim — empty string is preserved so
/// callers can distinguish unset from empty via <see cref="IsSet"/>.
/// </summary>
public static class ProcessEnvironment
{
    private static Func<string, string?> _read = static name => System.Environment.GetEnvironmentVariable(name);

    /// <summary>Reads a variable; null when unset, verbatim otherwise (empty preserved).</summary>
    public static string? Get(string name) => _read(name);

    /// <summary>Reads a variable with a fallback for unset OR empty.</summary>
    public static string GetOrDefault(string name, string fallback) =>
        string.IsNullOrEmpty(_read(name)) ? fallback : _read(name)!;

    /// <summary>True when the variable is set to a non-empty value.</summary>
    public static bool IsSet(string name) => !string.IsNullOrEmpty(_read(name));

    /// <summary>
    /// Test hook: replaces the reader for the duration of a test. Pass
    /// <see langword="null"/> to restore the process-environment reader.
    /// </summary>
    public static void OverrideReaderForTests(Func<string, string?>? reader)
    {
        _read = reader ?? (static name => System.Environment.GetEnvironmentVariable(name));
    }
}
