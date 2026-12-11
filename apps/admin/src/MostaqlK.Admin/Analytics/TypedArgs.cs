using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

/// <summary>Argument-coercion helpers bridging raw call-site literals to typed analytics contracts.</summary>
internal static class TypedArgs
{
    public static NonEmptyString K(string value) => NonEmptyString.From(PlainString.From(value));

    public static NonEmptyString K(NonEmptyString value) => value;

    public static NonEmptyString K(PlainString value) => NonEmptyString.From(value);

    public static NonEmptyString NES(string sql) => NonEmptyString.From(PlainString.From(sql));

    public static NonEmptyString NES(NonEmptyString sql) => sql;

    public static FilePathBrand FP(string path) => FilePathBrand.From(PlainString.From(path));

    public static FilePathBrand FP(FilePathBrand path) => path;

    public static PlainString PS(string? value) => PlainString.From(value);

    public static PlainInt PI(int value) => PlainInt.From(value);

    public static PlainLong PL(long value) => PlainLong.From(value);

    public static PlainDecimal PD(decimal value) => PlainDecimal.From(value);

    public static PlainDouble PDB(double value) => PlainDouble.From(value);

    public static PlainBool PB(bool value) => PlainBool.From(value);

    public static SourceId SID(string value) => SourceId.From(PlainString.From(value));

    public static SourceId SID(SourceId value) => value;

    public static SiteProjectId SPID(long value) => SiteProjectId.From(PlainLong.From(value));

    public static SiteProjectId SPID(SiteProjectId value) => value;

    public static FiniteDouble FD(double value) => FiniteDouble.From(PlainDouble.From(value));

    public static NonNegativeDouble NND(double value) => NonNegativeDouble.From(PlainDouble.From(value));
}

