namespace MostaqlK.Core.Environment;

/// <summary>
/// Strict, pure environment validation. Callers pass the already-read values
/// (the surface seam owns the read); this module owns the policy: required
/// per mode, empty-string-is-missing, forbidden-in-mode combinations, and
/// loopback rules. It never touches the process environment itself.
/// </summary>
public static class EnvironmentValidator
{
    /// <summary>
    /// Validates <paramref name="values"/> against the registry for
    /// <paramref name="mode"/>, scoped to the given owner surfaces (a
    /// descriptor applies when its <c>OwnerSurfaces</c> lists the surface,
    /// "all", or "shared"). Returns every violation found (empty when
    /// valid). Secret values are never echoed — only variable names.
    /// </summary>
    public static IReadOnlyList<EnvironmentConfigException> Validate(
        IReadOnlyDictionary<string, string?> values,
        EnvironmentMode mode,
        params string[] surfaces)
    {
        var violations = new List<EnvironmentConfigException>();

        foreach (var descriptor in EnvironmentRegistry.All)
        {
            if (descriptor.Key.EndsWith('*'))
            {
                continue; // families are validated by their owner seam
            }

            if (!AppliesToSurfaces(descriptor.OwnerSurfaces, surfaces))
            {
                continue;
            }

            var raw = values.TryGetValue(descriptor.Key, out var v) ? v : null;
            var isEmpty = string.IsNullOrWhiteSpace(raw);

            if (descriptor.IsRequiredIn(mode) && isEmpty)
            {
                violations.Add(EnvironmentConfigException.Create(
                    EnvironmentViolationCodes.MissingVariable,
                    $"{descriptor.Key} is required in {EnvironmentModeParser.ToCanonicalName(mode)} mode ({descriptor.OwnerSurfaces} surface). {descriptor.Description}"));
                continue;
            }

            if (isEmpty)
            {
                continue;
            }

            // Loopback upstream rule: URLs that point at loopback are forbidden
            // in production for every surface, and in staging for every surface
            // except web (which may rehearse locally). Test/tooling-owned
            // descriptors are exempt — a harness URL is loopback by definition.
            var owners = OwnerTokens(descriptor.OwnerSurfaces);
            var testOwned = owners.Contains("tests", StringComparer.Ordinal)
                || owners.Contains("scripts", StringComparer.Ordinal)
                || owners.Contains("tools", StringComparer.Ordinal);
            var forbidLoopback = mode == EnvironmentMode.Production
                || (mode == EnvironmentMode.Staging && !surfaces.Contains("web", StringComparer.Ordinal));
            if (forbidLoopback
                && !testOwned
                && descriptor.Key.EndsWith("URL", StringComparison.Ordinal)
                && EnvironmentLoopback.IsLoopbackUrl(raw!))
            {
                violations.Add(EnvironmentConfigException.Create(
                    EnvironmentViolationCodes.ForbiddenInMode,
                    $"{descriptor.Key} points at a loopback origin, which is forbidden in {EnvironmentModeParser.ToCanonicalName(mode)} mode."));
            }
        }

        return violations;
    }

    /// <summary>Throws an aggregated <see cref="EnvironmentConfigException"/> when any violation exists.</summary>
    public static void ThrowIfInvalid(
        IReadOnlyDictionary<string, string?> values,
        EnvironmentMode mode,
        params string[] surfaces)
    {
        var violations = Validate(values, mode, surfaces);
        if (violations.Count == 0)
        {
            return;
        }

        var joined = string.Join(" ", violations.Select(v => v.Message));
        throw EnvironmentConfigException.Create(
            violations[0].Code,
            violations.Count == 1
                ? joined
                : $"Environment validation failed with {violations.Count} violations: {joined}");
    }

    private static string[] OwnerTokens(string ownerSurfaces) =>
        ownerSurfaces.Split([',', '/', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool AppliesToSurfaces(string ownerSurfaces, string[] surfaces)
    {
        var owners = OwnerTokens(ownerSurfaces);
        foreach (var surface in surfaces)
        {
            if (owners.Contains("all", StringComparer.Ordinal)
                || owners.Contains(surface, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
