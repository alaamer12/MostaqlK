using MostaqlK.Core.Layers;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Settings;

/// <summary>The composed settings rows for one source, plus overrides that named a missing key.</summary>
public sealed record ComposedSettings(
    IReadOnlyList<SettingsDescriptor> Descriptors,
    IReadOnlyList<SettingKey> IgnoredOverrides);

/// <summary>
/// Folds the settings layers into the effective row list for the active source:
/// base built-ins at <c>{}</c>, source adds/overrides at <c>{source: X}</c>, tie-breakers at
/// multi-coordinate keys. Patches merge field-wise; a full descriptor for an existing key
/// replaces it. Two same-specificity layers touching one field fail loudly (never resolved by
/// registration order), and an override for a removed key is dropped — so deleting a descriptor
/// line from the catalog can never crash the next run.
/// </summary>
public static partial class SettingsCatalog
{
    public static ComposedSettings Compose(
        ISourceDescriptor source,
        IReadOnlyList<ISourceSettingsContribution> contributions,
        IReadOnlyList<SettingsDescriptor>? baseLayer = null,
        AppSurface? surface = null)
    {
        AppSurface? activeSurface = surface ?? (CurrentPlatform.Current == AppPlatform.Headless ? null : CurrentPlatform.Surface);
        var ctx = LayerContext.For(source.Id, surfaceOverride: activeSurface);
        var rows = new Dictionary<SettingKey, List<LayerRegistration<SettingsDescriptor>>>();

        void Register(LayerKey key, SettingsDescriptor d)
        {
            // OnlyForSurface rides the layer system: the descriptor is bound to a
            // {surface=…} coordinate so the resolver — not a manual post-filter —
            // decides visibility. Headless composition (activeSurface null) keeps
            // the legacy include-everything behavior.
            if (d.OnlyForSurface is { } requiredSurface && activeSurface is not null)
            {
                key = WithSurfaceCoordinate(key, requiredSurface);
            }

            if (!rows.TryGetValue(d.Key, out var list))
            {
                list = [];
                rows[d.Key] = list;
            }

            list.Add(new LayerRegistration<SettingsDescriptor>(key, d));
        }

        static LayerKey WithSurfaceCoordinate(LayerKey key, AppSurface surface)
        {
            if (key.Coordinates.Any(c => c.Axis == LayerAxis.Surface))
            {
                return key;
            }

            return new LayerKey(
                [.. key.Coordinates, new LayerCoordinate(LayerAxis.Surface, NonEmptyString.From(surface.ToWire()))]);
        }

        foreach (var d in baseLayer ?? Builtin)
        {
            Register(LayerKey.Base, d);
        }

        var patches = new List<LayerRegistration<SettingsDescriptorPatch>>();
        foreach (var c in contributions)
        {
            var key = LayerKey.For(LayerAxis.Source, c.Source.Primitive.AsNonEmpty());
            foreach (var d in c.Adds)
            {
                Register(key, d);
            }

            foreach (var p in c.Overrides)
            {
                patches.Add(new LayerRegistration<SettingsDescriptorPatch>(key, p));
            }
        }

        // Overrides aimed at keys that no longer exist are dropped, not fatal: removing a
        // descriptor must not break the source that once customized it.
        var ignored = patches
            .Where(p => p.Key.Matches(ctx).Value && !rows.ContainsKey(p.Value.Key))
            .Select(p => p.Value.Key)
            .Distinct()
            .ToList();

        var result = new List<SettingsDescriptor>();

        foreach (var (key, registrations) in rows)
        {
            var seam = NonEmptyString.From(PlainString.From($"settings:{key}"));
            // Additive seam: a row a source contributed for coordinates this context does not
            // satisfy is simply absent here (not a missing-base failure).
            var chain = LayerResolver.ResolveChain(seam, registrations, ctx, requireBase: PlainBool.False);
            if (chain.Count == 0)
            {
                continue;
            }

            var descriptor = chain[0].Value;
            var fieldOwners = new Dictionary<NonEmptyString, (int Specificity, LayerKey Key)>();

            foreach (var layer in chain.Skip(1))
            {
                descriptor = layer.Value; // full replace wins outright
                fieldOwners.Clear();
            }

            foreach (var reg in patches.Where(p => p.Value.Key == key && p.Key.Matches(ctx).Value).OrderBy(p => p.Key.Specificity.Value))
            {
                foreach (var field in reg.Value.SetFields())
                {
                    if (fieldOwners.TryGetValue(field, out var owner) && owner.Specificity == reg.Key.Specificity.Value)
                    {
                        throw new AmbiguousLayerException(
                            NonEmptyString.From(PlainString.From($"{seam}.{field}")),
                            [owner.Key, reg.Key]);
                    }

                    fieldOwners[field] = (reg.Key.Specificity.Value, reg.Key);
                }

                descriptor = reg.Value.ApplyTo(descriptor);
            }

            if (descriptor.Visible.Value && EvaluateFlag(descriptor.VisibilityFlag, source).Value)
            {
                result.Add(descriptor);
            }
        }

        // Band order is data, not arrival order: a section header's Order IS its band's rank (system 0,
        // platform 10, a source's own section 12…, actions 90), so a contributed section places itself
        // without the shared catalog knowing its name. A header always renders first inside its own band
        // whatever that number is — otherwise the field would mean two things at once and a row with a
        // small Order (the save button's 10) would jump above the band that ranks at 90. Every other
        // row's Order is purely its position inside its band. A section with no header keeps appearance
        // order, after every ranked one.
        var headerRank = new Dictionary<NonEmptyString, int>();
        var appearance = new List<NonEmptyString>();
        foreach (var d in result)
        {
            var section = d.Section;
            if (d.Shape == SettingsShape.SectionHeader && !headerRank.ContainsKey(section))
            {
                headerRank[section] = d.Order.Value;
            }

            if (!appearance.Contains(section))
            {
                appearance.Add(section);
            }
        }

        var sectionRank = appearance
            .OrderBy(s => headerRank.TryGetValue(s, out var rank) ? rank : int.MaxValue)
            .ThenBy(appearance.IndexOf)
            .Select((section, index) => (section, index))
            .ToDictionary(x => x.section, x => x.index);

        return new ComposedSettings(
            result
                .OrderBy(d => sectionRank.TryGetValue(d.Section, out var s) ? s : int.MaxValue)
                .ThenBy(d => d.Shape == SettingsShape.SectionHeader ? 0 : 1)
                .ThenBy(d => d.Order.Value)
                .ToList(),
            ignored);
    }

    /// <summary>Named visibility conditions evaluated against the live source descriptor.</summary>
    private static PlainBool EvaluateFlag(PlainString flag, ISourceDescriptor source) => flag.Value switch
    {
        "" => PlainBool.True,
        "NeedsSessionForFullEnrichment" => source.Capabilities.NeedsSessionForFullEnrichment,
        // The negation exists as its own name so a module can contribute the "this source works
        // without a session" read-out as data. Without it the module would have to ask the shared
        // page to branch on a capability, which is the branch this seam exists to remove.
        "WorksWithoutSession" => !source.Capabilities.NeedsSessionForFullEnrichment,
        "HasSupervisedFlag" => source.Capabilities.HasSupervisedFlag,
        "HasCurrencySuffix" => PlainBool.From(!string.IsNullOrEmpty(source.CurrencySuffix.Value)),
        // Host-capability flag: real ITokenMint implementations ship on Windows (WebView2),
        // Android (WebView), and iOS (WKWebView); MacCatalyst and Headless use UnavailableTokenMint.
        "HasTokenMint" => PlainBool.From(CurrentPlatform.Current is AppPlatform.Windows or AppPlatform.Android or AppPlatform.iOS),
        "Never" => PlainBool.False,
        // An unknown flag stays visible: a typo hides nothing and fails loudly in review,
        // while silently hiding a row would look like a data-loss bug to users.
        _ => PlainBool.True,
    };
}
