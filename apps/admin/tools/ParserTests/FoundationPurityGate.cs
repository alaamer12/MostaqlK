namespace ParserTests;

/// <summary>
/// G9 — Foundation purity gate (ff/fc plan Phase 7 Ring 4):
/// <c>packages/MostaqlK.Foundation</c> is the domain-agnostic core. It must never
/// name a product source, a product feature domain, or a host/domain facade —
/// those live in <c>capabilities/</c>, <c>sources/</c>, <c>runtime/</c>, and the
/// app hosts. Surface/platform axes (<c>AppSurface.Telegram</c>,
/// <c>LayerAxis.Telegram</c>, env-registry entries for the Telegram host) are
/// generic host vocabulary owned by the environment SSOT and are NOT product
/// coupling, so "Telegram" is intentionally not in the banned token set; the
/// narrower access/config cores already carry the stricter
/// <see cref="AccessVesselGate"/> literal scan.
/// </summary>
internal static partial class FoundationPurityGate
{
    // boundary: regex over Foundation source text for product/domain identifiers
    [System.Text.RegularExpressions.GeneratedRegex(
        @"\b(?:Mostaql(?!K)|Nafezly|Upwork|Personalization|BidHistory|MostaqlKFlags|MobileFlags|AdminFlags|TelegramFlags|ISourcesFeatureFacade|IMobileFeatureFacade|IAdminFeatureFacade|ITelegramFeatureFacade)\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex ProductLiteralPattern();

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        var foundationDir = System.IO.Path.Combine(root, "packages", "MostaqlK.Foundation");
        if (!System.IO.Directory.Exists(foundationDir))
        {
            check("foundation-purity: packages/MostaqlK.Foundation exists", false, foundationDir);
            return;
        }

        var hits = new List<string>();
        var scanned = 0;
        foreach (var file in System.IO.Directory.EnumerateFiles(foundationDir, "*.cs", System.IO.SearchOption.AllDirectories))
        {
            var rel = file[(root.Length + 1)..].Replace('\\', '/');
            if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            scanned++;
            var text = System.IO.File.ReadAllText(file);
            foreach (System.Text.RegularExpressions.Match match in ProductLiteralPattern().Matches(text))
            {
                hits.Add($"{rel}: '{match.Value}'");
            }
        }

        check("foundation-purity: Foundation .cs scan covered the assembly", scanned >= 30, $"scanned={scanned}");
        check("foundation-purity: zero product/domain literals or facades in Foundation",
            hits.Count == 0,
            hits.Count == 0 ? null : string.Join("; ", hits.Take(8)));
    }
}
