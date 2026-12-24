using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin codec for the enums persisted as TEXT in telegram.sv1.db
/// (bugfree: the wire form is defined once, here — repositories never spell the
/// literals themselves). Unknown stored values degrade to the safest state.
/// </summary>
public static class SubscriberStateCodec
{
    /// <summary>Canonical TEXT form written to <c>state</c>/<c>onboarding_step</c> columns.</summary>
    public static string ToStorage(SubscriberState state) => state switch
    {
        SubscriberState.Active => "active",
        SubscriberState.Paused => "paused",
        SubscriberState.Blocked => "blocked",
        _ => "onboarding",
    };

    /// <summary>Canonical TEXT form written to the <c>onboarding_step</c> column.</summary>
    public static string ToStorage(OnboardingStep step) => step switch
    {
        OnboardingStep.Categories => "categories",
        OnboardingStep.Confirm => "confirm",
        OnboardingStep.Complete => "complete",
        _ => "sources",
    };

    /// <summary>Canonical TEXT form written to the <c>pending_input</c> column; None → NULL.</summary>
    public static string? ToStorage(PendingInputKind pending) => pending switch
    {
        PendingInputKind.Query => "query",
        _ => null,
    };

    /// <summary>Parses a stored <c>state</c> value; unknown → <see cref="SubscriberState.Onboarding"/>.</summary>
    public static SubscriberState ParseState(string value) => value switch
    {
        "active" => SubscriberState.Active,
        "paused" => SubscriberState.Paused,
        "blocked" => SubscriberState.Blocked,
        _ => SubscriberState.Onboarding,
    };

    /// <summary>Parses a stored <c>onboarding_step</c> value; unknown → <see cref="OnboardingStep.Sources"/>.</summary>
    public static OnboardingStep ParseStep(string value) => value switch
    {
        "categories" => OnboardingStep.Categories,
        "confirm" => OnboardingStep.Confirm,
        "complete" => OnboardingStep.Complete,
        _ => OnboardingStep.Sources,
    };

    /// <summary>Parses a stored <c>pending_input</c> value; unknown/NULL → <see cref="PendingInputKind.None"/>.</summary>
    public static PendingInputKind ParsePendingInput(string? value) => value switch
    {
        "query" => PendingInputKind.Query,
        _ => PendingInputKind.None,
    };
}

/// <summary>
/// Single-origin language conventions for the bot: the default language for new
/// subscribers and the set of languages the built-in copy packs serve. Callbacks
/// and stored tags are validated through <see cref="LanguageTag"/> — never raw strings.
/// </summary>
public static class TelegramLanguages
{
    /// <summary>Language assigned to a brand-new subscriber (product default: Arabic-first).</summary>
    public static LanguageTag NewSubscriberDefault { get; } = LanguageTag.Arabic;

    /// <summary>Whether <paramref name="tag"/> maps to a shipped copy pack.</summary>
    public static bool IsSupported(LanguageTag tag) =>
        tag == LanguageTag.Arabic || tag == LanguageTag.English;

    /// <summary>Canonical wire form (callback data, stored tags) for <paramref name="tag"/>.</summary>
    public static string WireValue(LanguageTag tag) => tag.ToString();

    /// <summary>Native endonym shown on language-picker buttons — locale-invariant.</summary>
    public static string DisplayName(LanguageTag tag) =>
        tag == LanguageTag.Arabic ? "العربية" : "English";

    /// <summary>Parses a BCP-47-ish wire tag into a supported <see cref="LanguageTag"/>, else null.</summary>
    public static LanguageTag? ParseSupported(string? wireTag)
    {
        if (wireTag is null || !LanguageTag.TryFrom(PlainString.From(wireTag), out var tag))
        {
            return null;
        }

        for (var current = (LanguageTag?)tag; current is { } t; current = t.Parent)
        {
            if (IsSupported(t))
            {
                return t;
            }
        }

        return null;
    }
}
