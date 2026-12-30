using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>The closed set of inline-keyboard callback intents.</summary>
public enum BotCallbackKind
{
    LanguageSwitch,
    SourceToggle,
    CategoryToggle,
    CategoryPage,
    Next,
    Confirm,
    Restart,
    CancelQuery,
    Upgrade,
    Unknown,
}

/// <summary>
/// A decoded callback payload: the intent plus its argument (source wire id,
/// category ordinal, page index, or language wire tag; empty for flag intents).
/// </summary>
public readonly record struct BotCallback(BotCallbackKind Kind, PlainString Argument);

/// <summary>
/// Single origin for the <c>tg:*</c> callback wire format — the 64-byte-capped
/// <see cref="TelegramCallbackData"/> strings keyboards emit and inbound
/// callbacks decode. Encode helpers throw on contract violations (TG-001);
/// <see cref="Parse"/> never throws and maps anything unrecognized to
/// <see cref="BotCallbackKind.Unknown"/>.
/// </summary>
public static class TelegramCallbackCodec
{
    private const string Prefix = "tg:";
    private const string LangPrefix = Prefix + "lang:";
    private const string SourcePrefix = Prefix + "src:";
    private const string CategoryPrefix = Prefix + "cat:";
    private const string CategoryPagePrefix = Prefix + "catp:";
    private const string NextWire = Prefix + "next";
    private const string ConfirmWire = Prefix + "ok";
    private const string RestartWire = Prefix + "restart";
    private const string CancelQueryWire = Prefix + "cancelq";
    private const string UpgradePrefix = Prefix + "upg:";

    /// <summary>Prebuilt singleton payloads for the flag intents.</summary>
    public static readonly TelegramCallbackData Next = Build(NextWire);
    public static readonly TelegramCallbackData Confirm = Build(ConfirmWire);
    public static readonly TelegramCallbackData Restart = Build(RestartWire);
    public static readonly TelegramCallbackData CancelQuery = Build(CancelQueryWire);

    public static TelegramCallbackData Language(LanguageTag languageTag) =>
        Build(LangPrefix + TelegramLanguages.WireValue(languageTag).Value);

    public static TelegramCallbackData Source(SourceId sourceId) =>
        Build(SourcePrefix + sourceId);

    /// <summary>
    /// Category callbacks carry the ordinal into the fetched vocabulary, not the slug —
    /// skill names are unbounded-length UTF-8 and would blow the 64-byte wire cap.
    /// </summary>
    public static TelegramCallbackData Category(NonNegativeInt categoryIndex) =>
        Build(CategoryPrefix + categoryIndex.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Pagination callback for the category picker inline keyboard.</summary>
    public static TelegramCallbackData CategoryPage(NonNegativeInt pageIndex) =>
        Build(CategoryPagePrefix + pageIndex.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Upgrade-intent callback carrying the <see cref="UpgradeActionKey"/> wire
    /// value (ADR-0021). Keys are short operator vocabulary; the 64-byte
    /// <see cref="TelegramCallbackData"/> cap rejects oversized payloads.
    /// </summary>
    public static TelegramCallbackData Upgrade(UpgradeActionKey actionKey) =>
        Build(UpgradePrefix + actionKey);

    /// <summary>Decodes a wire payload into a typed intent; unknown shapes → Unknown.</summary>
    public static BotCallback Parse(TelegramCallbackData data)
    {
        var wire = data.ToString();
        if (string.Equals(wire, NextWire, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.Next, PlainString.Empty);
        }

        if (string.Equals(wire, ConfirmWire, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.Confirm, PlainString.Empty);
        }

        if (string.Equals(wire, RestartWire, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.Restart, PlainString.Empty);
        }

        if (string.Equals(wire, CancelQueryWire, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.CancelQuery, PlainString.Empty);
        }

        if (wire.StartsWith(LangPrefix, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.LanguageSwitch, PlainString.From(wire[LangPrefix.Length..]));
        }

        if (wire.StartsWith(SourcePrefix, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.SourceToggle, PlainString.From(wire[SourcePrefix.Length..]));
        }

        if (wire.StartsWith(CategoryPagePrefix, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.CategoryPage, PlainString.From(wire[CategoryPagePrefix.Length..]));
        }

        if (wire.StartsWith(CategoryPrefix, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.CategoryToggle, PlainString.From(wire[CategoryPrefix.Length..]));
        }

        if (wire.StartsWith(UpgradePrefix, StringComparison.Ordinal))
        {
            return new BotCallback(BotCallbackKind.Upgrade, PlainString.From(wire[UpgradePrefix.Length..]));
        }

        return new BotCallback(BotCallbackKind.Unknown, PlainString.Empty);
    }

    private static TelegramCallbackData Build(string wire) =>
        TelegramCallbackData.From(PlainString.From(wire));
}
