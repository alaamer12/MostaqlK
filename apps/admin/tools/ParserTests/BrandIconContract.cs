using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using MostaqlK.Core.Sources;

namespace ParserTests;

/// <summary>
/// Every source module's brand contract: the artwork a toast is built from is a requirement of the
/// module, not an optional extra the notification code happens to find.
/// </summary>
internal static class BrandIconContract
{
    /// <summary>
    /// The modules this build ships, taken from the <see cref="ISourceModule"/> types in the engine
    /// assembly rather than from a list written here. A literal array is the bug this replaces: the
    /// third source added to <c>Sources/&lt;Name&gt;/</c> would have escaped every brand rule below
    /// without anything failing, because nothing here knew it existed.
    /// </summary>
    private static readonly ISourceDescriptor[] Modules = RegisteredModules()
        .OrderBy(descriptor => descriptor.Id.ToString(), StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// Where the app's notification and brand code actually lives. Each entry must still exist Ã¢â‚¬â€ see
    /// <see cref="VerifyNoHardcodedToastImages"/> Ã¢â‚¬â€ because a stale path that is quietly filtered out
    /// is how this guard ended up scanning none of the engine's branding after the extraction.
    /// </summary>
    internal static readonly string[] NotificationCodeDirs =
    [
        $"{RepoPaths.CapabilitiesRoot}/Core/Notifications",
        $"{RepoPaths.MauiSharedRoot}/Infrastructure/Notifications",
        $"{RepoPaths.MauiSharedRoot}/Features/Notifications",
        $"{RepoPaths.DesktopRoot}/Infrastructure/Notifications",
        "apps/admin/src/MostaqlK.Admin/Components",
    ];

    internal static readonly string[] NotificationCodePatterns = ["*.cs", "*.razor"];

    /// <summary>
    /// The files the four folders hold today (5 + 10 + 3 + 29). The pre-fix scan reached only the 10
    /// desktop files, so a count near that means the engine or Admin half went unlooked at.
    /// </summary>
    private const int ScannedFileFloor = 40;

    /// <summary>
    /// Checks that each registered module names its own icon, that the name follows the
    /// <c>icon_{sourceId}</c> convention, that the vector exists in <c>Resources/Images</c>, and that
    /// nothing else in the app hard-codes a per-module toast image.
    /// <para>
    /// The floor is the point of the whole check: a scan that inspects no module passes silently, and
    /// this repo has been bitten by a vacuous-green assertion before.
    /// </para>
    /// </summary>
    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        var sharedImages = RepoPaths.MauiSharedPath(root, "Resources", "Images");
        var desktopImages = RepoPaths.DesktopPath(root, "Resources", "Images");
        var moduleTypes = ModuleTypes().Count();

        check("brand: the icon contract enumerates every source module, not a written-out list",
            Modules.Length == moduleTypes,
            $"{Modules.Length} descriptors from {moduleTypes} ISourceModule types");

        check("brand: at least three source modules are registered for the icon contract",
            Modules.Length >= 3, $"{Modules.Length} modules");

        foreach (var module in Modules)
        {
            var name = module.RailIconImageName.Value;
            check($"brand: {module.Id.ToString()} names the icon its toast art is built from",
                !string.IsNullOrWhiteSpace(name), name ?? "null");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            check($"brand: {module.Id.ToString()} follows the icon_{{source}} convention",
string.Equals(name, $"icon_{module.Id.ToString()}", StringComparison.Ordinal), name);

            var sharedSvg = Path.Combine(sharedImages, $"{name}.svg");
            var desktopSvg = Path.Combine(desktopImages, $"{name}.svg");
            check($"brand: {module.Id.ToString()} ships Resources/Images/{name}.svg",
                File.Exists(sharedSvg) || File.Exists(desktopSvg), sharedSvg);

            // The hero area is a fixed box the shell stretches any image to fill (364x180 at 100%),
            // so the band cannot be generated from colors the way the badge can Ã¢â‚¬â€ it has to be cut by
            // hand. Requiring the file is what stops a new module shipping a distorted band.
            var bannerName = module.ToastBannerImageName.Value;
            check($"brand: {module.Id.ToString()} names its toast banner",
                !string.IsNullOrWhiteSpace(bannerName) && string.Equals(bannerName, $"banner_{module.Id.ToString()}", StringComparison.Ordinal),
                bannerName ?? "null");
            var sharedBanner = Path.Combine(sharedImages, $"{bannerName}.png");
            var desktopBanner = Path.Combine(desktopImages, $"{bannerName}.png");
            check($"brand: {module.Id.ToString()} ships Resources/Images/{bannerName}.png",
                File.Exists(sharedBanner) || File.Exists(desktopBanner), desktopBanner);
        }
    }

    /// <summary>
    /// The shared notification code must reach a module's art through its descriptor, never by naming
    /// the module. A literal here would be a second, quieter source of truth that stops following a
    /// rename the moment one happens.
    /// </summary>
    public static void VerifyNoHardcodedToastImages(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        var declared = Modules
            .SelectMany(m => new[] { m.RailIconImageName.Value, m.ToastBannerImageName.Value })
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var offenders = new List<string>();
        var missing = new List<string>();
        var scanned = 0;
        foreach (var directory in NotificationCodeDirs)
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                missing.Add(directory);
                continue;
            }

            foreach (var pattern in NotificationCodePatterns)
            {
                foreach (var file in Directory.EnumerateFiles(path, pattern, SearchOption.AllDirectories))
                {
                    scanned++;
                    var text = File.ReadAllText(file);
                    foreach (Match match in Regex.Matches(text, "\"(?<name>(?:icon|banner)_[a-z0-9]+)\"", RegexOptions.None, TimeSpan.FromSeconds(1)))
                    {
                        if (declared.Contains(match.Groups["name"].Value))
                        {
                            offenders.Add($"{Path.GetRelativePath(root, file)}: {match.Groups["name"].Value}");
                        }
                    }
                }
            }
        }

        // Coverage is asserted on its own, never folded into the offender result: the old check passed
        // green while scanning nothing that mattered, which is the failure this guard exists to catch.
        check("brand: the icon-literal scan still covers every folder it declares",
            missing.Count == 0,
            missing.Count == 0 ? $"{scanned} files scanned" : $"missing: {string.Join(", ", missing)}");

        check("brand: the icon-literal scan reaches the shared engine and admin code",
            scanned >= ScannedFileFloor,
            $"{scanned} files scanned");

        check("brand: no notification file names a module's icon as a literal",
            offenders.Count == 0,
            offenders.Count == 0 ? $"{scanned} files scanned" : string.Join("; ", offenders));
    }

    internal static IEnumerable<Type> ModuleTypes()
    {
        var seenTypes = new HashSet<Type>();
        foreach (var assembly in CandidateModuleAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray();
            }

            foreach (var type in types)
            {
                if (typeof(ISourceModule).IsAssignableFrom(type)
                    && !type.IsAbstract
                    && !type.IsInterface
                    && seenTypes.Add(type))
                {
                    yield return type;
                }
            }
        }
    }

    private static IEnumerable<Assembly> CandidateModuleAssemblies()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name;
            if (name is not null && seen.Add(name))
            {
                yield return assembly;
            }
        }

        if (!Directory.Exists(AppContext.BaseDirectory))
        {
            yield break;
        }

        foreach (var dll in Directory.EnumerateFiles(AppContext.BaseDirectory, "MostaqlK.Sources.*.dll", SearchOption.TopDirectoryOnly))
        {
            AssemblyName assemblyName;
            try
            {
                assemblyName = AssemblyName.GetAssemblyName(dll);
            }
            catch
            {
                continue;
            }

            if (assemblyName.Name is not null && seen.Add(assemblyName.Name))
            {
                Assembly? loaded = null;
                try
                {
                    loaded = Assembly.Load(assemblyName);
                }
                catch
                {
                    // Ignore assemblies that cannot be loaded in a partial test host.
                }

                if (loaded is not null)
                {
                    yield return loaded;
                }
            }
        }
    }

    private static IEnumerable<ISourceDescriptor> RegisteredModules()
    {
        foreach (var type in ModuleTypes())
        {
            // A module this guard cannot construct is a module it must not pretend to have checked:
            // the count assertion in Verify turns the missing descriptor into a failure.
            if (type.GetConstructor(Type.EmptyTypes) is not null
                && Activator.CreateInstance(type) is ISourceModule module)
            {
                yield return module.Descriptor;
            }
        }
    }
}
