using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Drift gate verifying that every <c>FaGlyph</c> mapping in
/// <c>apps/mobile/UI/Controls/FaIcon.cs</c> resolves to a real glyph inside the bundled
/// FontAwesome 6 Free TTF <c>cmap</c> tables (<c>fa-solid-900.ttf</c> for <c>false</c> /
/// <c>FASolid</c>, <c>fa-regular-400.ttf</c> for <c>true</c> / <c>FARegular</c>).
/// Uses a zero-dependency OpenType <c>cmap</c> parser supporting format 4 and format 12.
/// </summary>
internal static partial class FaGlyphCmapGate
{
    private const int MinScannedMappings = 20;

    [GeneratedRegex(@"FaGlyph\.(\w+)\s*=>\s*\((0x[0-9A-Fa-f]+),\s*(true|false)\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex GlyphMappingPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path
    {
        string faIconPath = RepoPaths.MobilePath(root, "UI", "Controls", "FaIcon.cs");
        string solidFontPath = RepoPaths.MauiSharedPath(root, "Resources", "Fonts", "fa-solid-900.ttf");
        string regularFontPath = RepoPaths.MauiSharedPath(root, "Resources", "Fonts", "fa-regular-400.ttf");

        check("fa-glyph-cmap: FaIcon.cs and bundled FA6 TTF fonts exist",
            File.Exists(faIconPath) && File.Exists(solidFontPath) && File.Exists(regularFontPath),
            $"faIcon={File.Exists(faIconPath)} solid={File.Exists(solidFontPath)} regular={File.Exists(regularFontPath)}");

        if (!File.Exists(faIconPath) || !File.Exists(solidFontPath) || !File.Exists(regularFontPath))
        {
            return;
        }

        HashSet<int> solidCodePoints = ParseCmapCodePoints(File.ReadAllBytes(solidFontPath));
        HashSet<int> regularCodePoints = ParseCmapCodePoints(File.ReadAllBytes(regularFontPath));

        check("fa-glyph-cmap: parsed non-empty solid and regular TTF cmap tables",
            solidCodePoints.Count >= 500 && regularCodePoints.Count >= 100,
            $"solid={solidCodePoints.Count} regular={regularCodePoints.Count}");

        string source = File.ReadAllText(faIconPath);
        MatchCollection matches = GlyphMappingPattern().Matches(source);

        check($"fa-glyph-cmap: scanned >= {MinScannedMappings} FaGlyph mappings in FaIcon.cs",
            matches.Count >= MinScannedMappings,
            $"scanned={matches.Count}");

        List<string> missing = [];
        foreach (Match match in matches)
        {
            string name = match.Groups[1].Value;
            string hexLiteral = match.Groups[2].Value;
            bool isRegular = string.Equals(match.Groups[3].Value, "true", StringComparison.Ordinal);

            int codePoint = int.Parse(hexLiteral.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            HashSet<int> targetCmap = isRegular ? regularCodePoints : solidCodePoints;
            if (!targetCmap.Contains(codePoint))
            {
                string weight = isRegular ? "FARegular" : "FASolid";
                bool inOther = (isRegular ? solidCodePoints : regularCodePoints).Contains(codePoint);
                missing.Add($"{name} ({hexLiteral}, {weight}, inOtherWeight={inOther})");
            }
        }

        check("fa-glyph-cmap: every FaGlyph codepoint exists in its declared bundled TTF weight",
            missing.Count == 0,
            string.Join(" | ", missing));
    }

    private static HashSet<int> ParseCmapCodePoints(ReadOnlySpan<byte> data)
    {
        HashSet<int> codePoints = [];
        if (data.Length < 12)
        {
            return codePoints;
        }

        ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(4, 2));
        int cmapOffset = -1;
        int cmapLength = 0;

        for (int i = 0; i < numTables; i++)
        {
            int recordOffset = 12 + (i * 16);
            if (recordOffset + 16 > data.Length)
            {
                break;
            }

            string tag = Encoding.ASCII.GetString(data.Slice(recordOffset, 4));
            if (string.Equals(tag, "cmap", StringComparison.Ordinal))
            {
                cmapOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(recordOffset + 8, 4)));
                cmapLength = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(recordOffset + 12, 4)));
                break;
            }
        }

        if (cmapOffset < 0 || cmapOffset + 4 > data.Length || cmapOffset + cmapLength > data.Length)
        {
            return codePoints;
        }

        ushort numSubtables = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(cmapOffset + 2, 2));
        for (int i = 0; i < numSubtables; i++)
        {
            int encodingOffset = cmapOffset + 4 + (i * 8);
            if (encodingOffset + 8 > data.Length)
            {
                break;
            }

            ushort platformId = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(encodingOffset, 2));
            ushort encodingId = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(encodingOffset + 2, 2));
            uint subtableRelOffset = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(encodingOffset + 4, 4));

            // Only read Unicode-compatible cmap subtables (Unicode platform 0, or Windows UCS-2/UCS-4).
            bool isUnicode = platformId == 0 || (platformId == 3 && encodingId is 1 or 10);
            if (!isUnicode)
            {
                continue;
            }

            int subtableOffset = cmapOffset + checked((int)subtableRelOffset);
            if (subtableOffset + 2 > data.Length)
            {
                continue;
            }

            ushort format = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(subtableOffset, 2));
            if (format == 4)
            {
                ParseFormat4(data, subtableOffset, codePoints);
            }
            else if (format == 12)
            {
                ParseFormat12(data, subtableOffset, codePoints);
            }
        }

        return codePoints;
    }

    private static void ParseFormat4(ReadOnlySpan<byte> data, int subtableOffset, HashSet<int> codePoints)
    {
        if (subtableOffset + 14 > data.Length)
        {
            return;
        }

        ushort segCountX2 = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(subtableOffset + 6, 2));
        int segCount = segCountX2 / 2;

        int endCodesOffset = subtableOffset + 14;
        int startCodesOffset = endCodesOffset + (segCount * 2) + 2;
        int idDeltasOffset = startCodesOffset + (segCount * 2);
        int idRangeOffsetsBase = idDeltasOffset + (segCount * 2);

        if (idRangeOffsetsBase + (segCount * 2) > data.Length)
        {
            return;
        }

        for (int i = 0; i < segCount; i++)
        {
            ushort endCode = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(endCodesOffset + (i * 2), 2));
            ushort startCode = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(startCodesOffset + (i * 2), 2));
            short idDelta = BinaryPrimitives.ReadInt16BigEndian(data.Slice(idDeltasOffset + (i * 2), 2));
            int rangeOffsetPos = idRangeOffsetsBase + (i * 2);
            ushort idRangeOffset = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(rangeOffsetPos, 2));

            if (startCode == 0xFFFF && endCode == 0xFFFF)
            {
                continue;
            }

            for (int cp = startCode; cp <= endCode; cp++)
            {
                int glyphId;
                if (idRangeOffset == 0)
                {
                    glyphId = (cp + idDelta) & 0xFFFF;
                }
                else
                {
                    int glyphIndexPos = rangeOffsetPos + idRangeOffset + ((cp - startCode) * 2);
                    if (glyphIndexPos < 0 || glyphIndexPos + 2 > data.Length)
                    {
                        glyphId = 0;
                    }
                    else
                    {
                        ushort rawGlyph = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(glyphIndexPos, 2));
                        glyphId = rawGlyph == 0 ? 0 : (rawGlyph + idDelta) & 0xFFFF;
                    }
                }

                if (glyphId != 0)
                {
                    codePoints.Add(cp);
                }
            }
        }
    }

    private static void ParseFormat12(ReadOnlySpan<byte> data, int subtableOffset, HashSet<int> codePoints)
    {
        if (subtableOffset + 16 > data.Length)
        {
            return;
        }

        uint numGroups = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(subtableOffset + 12, 4));
        int groupsOffset = subtableOffset + 16;

        for (uint g = 0; g < numGroups; g++)
        {
            int entryOffset = groupsOffset + checked((int)(g * 12));
            if (entryOffset + 12 > data.Length)
            {
                break;
            }

            uint startCharCode = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(entryOffset, 4));
            uint endCharCode = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(entryOffset + 4, 4));
            uint startGlyphId = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(entryOffset + 8, 4));

            if (startGlyphId == 0 && startCharCode == endCharCode)
            {
                continue;
            }

            for (uint cp = startCharCode; cp <= endCharCode; cp++)
            {
                if (cp <= 0x10FFFF)
                {
                    codePoints.Add(checked((int)cp));
                }
            }
        }
    }
}
