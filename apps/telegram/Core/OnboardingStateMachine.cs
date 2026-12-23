using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure onboarding + command state machine (Ring 1: zero I/O). Maps
/// (snapshot, input) → (new snapshot, actions). All user-visible strings come from
/// <see cref="ITelegramCopyPack"/> — this file contains no literals.
/// Wizard: <c>/start</c> → sources picker → categories picker → confirm → active.
/// </summary>
public static class OnboardingStateMachine
{
    /// <summary>Callback-data prefix — Telegram caps callback_data at 64 bytes.</summary>
    public const string CallbackPrefix = "tg:";

    public static class Callbacks
    {
        public const string SourceToggle = CallbackPrefix + "src:";
        public const string CategoryToggle = CallbackPrefix + "cat:";
        public const string Next = CallbackPrefix + "next";
        public const string Confirm = CallbackPrefix + "ok";
        public const string Restart = CallbackPrefix + "restart";
        public const string LangPrefix = CallbackPrefix + "lang:";
    }

    /// <summary>Processes one input against <paramref name="subscriber"/>.</summary>
    public static (SubscriberSnapshot Next, IReadOnlyList<BotAction> Actions) Reduce(
        SubscriberSnapshot subscriber,
        BotInput input,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> availableSources,
        IReadOnlyList<string> availableCategories)
    {
        var command = input.Command?.TrimStart('/').ToLowerInvariant();
        if (command is not null)
        {
            return ReduceCommand(subscriber, command, copy, availableSources, availableCategories);
        }

        if (input.CallbackData is { } callbackData)
        {
            return ReduceCallback(subscriber, callbackData.ToString(), copy, availableSources, availableCategories);
        }

        return (subscriber, []);
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCommand(
        SubscriberSnapshot s,
        string command,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyList<string> categories)
    {
        switch (command)
        {
            case "start":
                return BeginOnboarding(s, copy, sources);
            case "prefs":
                return s.State is SubscriberState.Active or SubscriberState.Paused
                    ? BeginOnboarding(s, copy, sources)
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case "lang":
                return (s, [Message(copy.LanguagePicker(s.LanguageTag), LanguageKeyboard(copy))]);
            case "pause":
                return s.State == SubscriberState.Active
                    ? (s with { State = SubscriberState.Paused }, [Message(copy.Paused())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case "resume":
                return s.State == SubscriberState.Paused
                    ? (s with { State = SubscriberState.Active }, [Message(copy.Resumed())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case "stop":
                return (s with
                {
                    State = SubscriberState.Onboarding,
                    OnboardingStep = OnboardingStep.Sources,
                    Sources = new HashSet<SourceId>(),
                    Categories = new HashSet<string>(StringComparer.Ordinal),
                }, [Message(copy.Stopped())]);
            case "help":
                return (s, [Message(copy.Help(s.LanguageTag))]);
            default:
                return (s, [Message(copy.UnknownCommand(s.LanguageTag))]);
        }
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCallback(
        SubscriberSnapshot s,
        string callback,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyList<string> categories)
    {
        if (callback.StartsWith(Callbacks.LangPrefix, StringComparison.Ordinal))
        {
            var wire = callback[Callbacks.LangPrefix.Length..];
            var switched = TelegramLanguages.ParseSupported(wire) is { } lang
                ? s with { LanguageTag = lang }
                : s;
            return (switched, [Message(copy.LanguageSet(switched.LanguageTag))]);
        }

        if (callback == Callbacks.Restart)
        {
            return BeginOnboarding(s, copy, sources);
        }

        if (callback == Callbacks.Next)
        {
            return s.OnboardingStep switch
            {
                OnboardingStep.Sources =>
                    (s with { OnboardingStep = OnboardingStep.Categories },
                        CategoryPickerActions(s, copy, categories)),
                OnboardingStep.Categories =>
                    (s with { OnboardingStep = OnboardingStep.Confirm },
                        [Message(copy.ConfirmPrompt(s.LanguageTag),
                            [[(copy.ConfirmStep(s.LanguageTag), Callback(Callbacks.Confirm))],
                              [(copy.RestartLabel(s.LanguageTag), Callback(Callbacks.Restart))]])]),
                _ => (s, []),
            };
        }

        if (callback == Callbacks.Confirm)
        {
            return s.OnboardingStep == OnboardingStep.Confirm
                ? (s with
                {
                    State = SubscriberState.Active,
                    OnboardingStep = OnboardingStep.Complete,
                }, [Message(copy.WelcomeActive(s.LanguageTag))])
                : (s, []);
        }

        if (callback.StartsWith(Callbacks.SourceToggle, StringComparison.Ordinal)
            && s.OnboardingStep == OnboardingStep.Sources)
        {
            var wire = callback[Callbacks.SourceToggle.Length..];
            if (!SourceId.TryFrom(PlainString.From(wire), out var source)
                || !sources.Contains(source))
            {
                return (s, []);
            }

            var updated = s with { Sources = Toggle(s.Sources, source) };
            return (updated, SourcePickerActions(updated, copy, sources));
        }

        if (callback.StartsWith(Callbacks.CategoryToggle, StringComparison.Ordinal)
            && s.OnboardingStep == OnboardingStep.Categories)
        {
            var category = callback[Callbacks.CategoryToggle.Length..];
            if (!categories.Contains(category, StringComparer.Ordinal))
            {
                return (s, []);
            }

            var updated = s with { Categories = Toggle(s.Categories, category) };
            return (updated, CategoryPickerActions(updated, copy, categories));
        }

        return (s, []);
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) BeginOnboarding(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources)
    {
        var next = s with
        {
            State = SubscriberState.Onboarding,
            OnboardingStep = OnboardingStep.Sources,
            // /prefs re-enters onboarding with existing selections pre-checked;
            // /stop clears the sets before reaching here, so restart stays clean.
            Sources = new HashSet<SourceId>(s.Sources),
            Categories = new HashSet<string>(s.Categories, StringComparer.Ordinal),
        };
        return (next, SourcePickerActions(next, copy, sources));
    }

    private static IReadOnlyList<BotAction> SourcePickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources)
    {
        var keyboard = sources
            .Select(src => new[]
            {
                (Label: (s.Sources.Contains(src) ? "✅ " : "⬜ ") + src, CallbackData: Callback(Callbacks.SourceToggle + src)),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), Callback(Callbacks.Next))]);
        return [Message(copy.SourcePickerPrompt(s.LanguageTag, sources.Count), keyboard)];
    }

    private static IReadOnlyList<BotAction> CategoryPickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<string> categories)
    {
        var keyboard = categories
            .Select(cat => new[]
            {
                (Label: (s.Categories.Contains(cat) ? "✅ " : "⬜ ") + cat, CallbackData: Callback(Callbacks.CategoryToggle + cat)),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), Callback(Callbacks.Next))]);
        return [Message(copy.CategoryPickerPrompt(s.LanguageTag, categories.Count), keyboard)];
    }

    private static IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>> LanguageKeyboard(
        ITelegramCopyPack copy) =>
    [
        [(copy.LanguageName(LanguageTag.Arabic), Callback(Callbacks.LangPrefix + TelegramLanguages.WireValue(LanguageTag.Arabic)))],
        [(copy.LanguageName(LanguageTag.English), Callback(Callbacks.LangPrefix + TelegramLanguages.WireValue(LanguageTag.English)))],
    ];

    private static HashSet<T> Toggle<T>(IReadOnlySet<T> set, T value)
    {
        var next = new HashSet<T>(set);
        if (!next.Add(value))
        {
            next.Remove(value);
        }

        return next;
    }

    /// <summary>Builds a validated callback payload — throws only on contract violations (TG-001).</summary>
    private static TelegramCallbackData Callback(string wire) =>
        TelegramCallbackData.From(PlainString.From(wire));

    private static BotAction Message(string text, IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>>? keyboard = null) =>
        new(BotActionKind.SendMessage, text, keyboard);
}
