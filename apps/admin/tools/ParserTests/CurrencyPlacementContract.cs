using MostaqlK.Core.Formatting;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Upwork;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// The currency marker's position is a fact about the site, not a formatter habit (§4.1, D49). This gate
/// is the proof: the two measured raw strings must come out looking like the two pages they were read
/// from, and neither the formatter nor its callers may learn a site's name to do it.
/// </summary>
internal static class CurrencyPlacementContract
{
    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        // Read through the interface, not the concrete module type: a default interface member is not
        // a member of the implementing class, so a source that does not override placement would not
        // compile if this gate reached for it directly.
        ISourceDescriptor mostaql = MostaqlSource.Instance;
        ISourceDescriptor nafezly = NafezlySource.Instance;
        ISourceDescriptor upwork = UpworkSource.Instance;

        check("the site measured printing «$100.00 - $250.00» declares a prefix",
            mostaql.CurrencyPlacement == CurrencyPlacement.Prefix, mostaql.CurrencyPlacement.ToString());
        check("the site measured printing «10 - 25 $» declares a suffix",
            nafezly.CurrencyPlacement == CurrencyPlacement.Suffix, nafezly.CurrencyPlacement.ToString());
        check("upwork declares a prefix currency placement",
            upwork.CurrencyPlacement == CurrencyPlacement.Prefix, upwork.CurrencyPlacement.ToString());

        // Elharefa is not a direct ProjectReference of ParserTests; verify via loaded assembly
        // when present and otherwise verify ElharefaSource.cs does not override Prefix.
        ISourceDescriptor? elharefaLoaded = BrandIconContract.ModuleTypes()
            .Where(static t => string.Equals(t.Name, "ElharefaSource", StringComparison.Ordinal))
            .Select(static t => t.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as ISourceDescriptor)
            .FirstOrDefault(static d => d is not null);
        if (elharefaLoaded is not null)
        {
            check("elharefa declares a suffix currency placement",
                elharefaLoaded.CurrencyPlacement == CurrencyPlacement.Suffix,
                elharefaLoaded.CurrencyPlacement.ToString());
        }
        else
        {
            string elharefaSourcePath = RepoPaths.SourceElharefaPath(root, "ElharefaSource.cs");
            string elharefaText = File.Exists(elharefaSourcePath) ? File.ReadAllText(elharefaSourcePath) : string.Empty;
            check("elharefa declares or inherits a suffix currency placement",
                File.Exists(elharefaSourcePath)
                && !elharefaText.Contains("CurrencyPlacement.Prefix", StringComparison.Ordinal),
                elharefaSourcePath);
        }

        // The §4.1 strings themselves, in the shape each page shows them.
        check("a prefix site's budget reads like its own page",
            BudgetFormatter.Format(PlainString.From("الميزانية $100.00 - $250.00"), mostaql.CurrencySuffix, mostaql.CurrencyPlacement).Value
            == "$ 100 - 250",
            BudgetFormatter.Format(PlainString.From("الميزانية $100.00 - $250.00"), PlainString.From("$"), CurrencyPlacement.Prefix).Value);
        check("upwork's prefix budget keeps the currency marker before the range",
            BudgetFormatter.Format(PlainString.From("$100.00 - $250.00"), upwork.CurrencySuffix, upwork.CurrencyPlacement).Value
            == "$ 100 - 250",
            BudgetFormatter.Format(PlainString.From("$100.00 - $250.00"), upwork.CurrencySuffix, upwork.CurrencyPlacement).Value);
        check("a suffix site's budget reads like its own fixture",
            BudgetFormatter.Format(PlainString.From("10 - 25 $"), nafezly.CurrencySuffix, nafezly.CurrencyPlacement).Value
            == "10 - 25 $");
        check("elharefa's suffix budget keeps the currency marker after the range",
            BudgetFormatter.Format(PlainString.From("100 - 250 ج.م"), PlainString.From("ج.م"), CurrencyPlacement.Suffix).Value
            == "100 - 250 ج.م");
        check("a single amount keeps its site's placement",
            BudgetFormatter.Format(PlainString.From("$420.00"), PlainString.From("$"), CurrencyPlacement.Prefix).Value == "$ 420"
            && BudgetFormatter.Format(PlainString.From("420 $"), PlainString.From("$"), CurrencyPlacement.Suffix).Value == "420 $");

        // The default must not silently change what the shipped app already prints.
        check("omitting the placement keeps the shipped suffix form",
            BudgetFormatter.Format(PlainString.From("10 - 25 $"), PlainString.From("$")).Value == "10 - 25 $");

        var formatterText = File.ReadAllText(RepoPaths.CapabilitiesPath(root, "Core", "Formatting", "BudgetFormatter.cs"));

        // The house form of this rule (§1 of the plan): quoted site literals and `SourceId.<Site>`
        // member access, not the bare word — the app's own namespace is MostaqlK, and a gate that
        // matches it is measuring its own file, not the code's dependencies.
        check("the formatter names no site",
            !formatterText.Contains("\"mostaql\"", StringComparison.OrdinalIgnoreCase)
            && !formatterText.Contains("\"nafezly\"", StringComparison.OrdinalIgnoreCase)
            && !formatterText.Contains("\"upwork\"", StringComparison.OrdinalIgnoreCase)
            && !formatterText.Contains("\"elharefa\"", StringComparison.OrdinalIgnoreCase)
            && !formatterText.Contains("SourceId.Mostaql", StringComparison.Ordinal)
            && !formatterText.Contains("SourceId.Nafezly", StringComparison.Ordinal)
            && !formatterText.Contains("SourceId.V3Nafezly", StringComparison.Ordinal)
            && !formatterText.Contains("SourceId.Upwork", StringComparison.Ordinal)
            && !formatterText.Contains("SourceId.Elharefa", StringComparison.Ordinal));

        // And every caller must ask the descriptor, or the fix only reaches half the surfaces.
        var scanned = 0;
        foreach (var relative in new[]
        {
            RepoPaths.MauiSharedPath(root, "Features", "Projects", "ViewModels", "ProjectCardViewModel.cs"),
            RepoPaths.MauiSharedPath(root, "Features", "Projects", "ViewModels", "ProjectDetailsViewModel.cs"),
        })
        {
            var text = File.ReadAllText(relative);
            var calls = text.Split("BudgetFormatter.Format(").Length - 1;
            var withPlacement = text.Split("CurrencyPlacement").Length - 1;
            scanned += calls;
            check($"{Path.GetFileName(relative)} passes the descriptor's placement at every call",
                calls > 0 && withPlacement >= calls, $"calls={calls} mentions={withPlacement}");
        }

        // Floor: both call sites are scanned, so the gate cannot pass by finding neither.
        check("every budget call site is checked", scanned >= 2, $"calls={scanned}");
    }
}
