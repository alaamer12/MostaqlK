using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure onboarding + command state machine (Ring 1: zero I/O). Maps
/// (snapshot, input) → (new snapshot, actions). All user-visible strings come from
/// <see cref="ITelegramCopyPack"/> — this file contains no literals.
/// Commands arrive already parsed as <see cref="TelegramBotCommand"/> and
/// callbacks already decoded as <see cref="BotCallback"/> — the machine switches
/// on closed enums only. Wizard: <c>/start</c> → sources picker → categories
/// picker → confirm → active. Callback-driven steps edit the picker message in
/// place (<see cref="BotActionKind.EditMessage"/>); command-driven replies send
/// a new message — one evolving wizard message instead of chat spam.
/// </summary>
public static class OnboardingStateMachine
{
    /// <summary>Processes one input against <paramref name="subscriber"/>.</summary>
    public static (SubscriberSnapshot Next, IReadOnlyList<BotAction> Actions) Reduce(
        SubscriberSnapshot subscriber,
        BotInput input,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> availableSources,
        IReadOnlyList<string> availableCategories)
    {
        // pending_input is single-shot: any command or callback consumes it. Plain text is
        // intercepted by the application service before Reduce is ever called, so reaching
        // here with pending set means the user moved on — clear and proceed normally.
        var s = subscriber.PendingInput != PendingInputKind.None
            && (input.Command is not null || input.Callback is not null)
            ? subscriber with { PendingInput = PendingInputKind.None }
            : subscriber;

        if (input.Command is { } command)
        {
            return ReduceCommand(s, command, copy, availableSources);
        }

        if (input.Callback is { } callback)
        {
            return ReduceCallback(
                s, callback, copy, availableSources, availableCategories);
        }

        return (s, []);
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCommand(
        SubscriberSnapshot s,
        TelegramBotCommand command,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources)
    {
        switch (command)
        {
            case TelegramBotCommand.Start:
                return BeginOnboarding(s, copy, sources, editInPlace: false);
            case TelegramBotCommand.Prefs:
                return s.State is SubscriberState.Active or SubscriberState.Paused
                    ? BeginOnboarding(s, copy, sources, editInPlace: false)
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Lang:
                return (s, [Message(copy.LanguagePicker(s.LanguageTag), LanguageKeyboard(copy))]);
            case TelegramBotCommand.Pause:
                return s.State == SubscriberState.Active
                    ? (s with { State = SubscriberState.Paused }, [Message(copy.Paused())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Resume:
                return s.State == SubscriberState.Paused
                    ? (s with { State = SubscriberState.Active }, [Message(copy.Resumed())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Stop:
                return (s with
                {
                    State = SubscriberState.Onboarding,
                    OnboardingStep = OnboardingStep.Sources,
                    Sources = new HashSet<SourceId>(),
                    Categories = new HashSet<string>(StringComparer.Ordinal),
                }, [Message(copy.Stopped())]);
            case TelegramBotCommand.Filter:
                return (s with { PendingInput = PendingInputKind.Query },
                    [Message(copy.FilterPrompt(s.LanguageTag),
                        [[(copy.CancelLabel(s.LanguageTag), TelegramCallbackCodec.CancelQuery)]])]);
            case TelegramBotCommand.Help:
                return (s, [Message(copy.Help(s.LanguageTag))]);
            default:
                return (s, [Message(copy.UnknownCommand(s.LanguageTag))]);
        }
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCallback(
        SubscriberSnapshot s,
        BotCallback callback,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyList<string> categories)
    {
        // Every callback response edits the message that carried the keyboard —
        // the wizard is one evolving message, not a new bubble per tap.
        switch (callback.Kind)
        {
            case BotCallbackKind.LanguageSwitch:
                var switched = TelegramLanguages.ParseSupported(callback.Argument) is { } lang
                    ? s with { LanguageTag = lang }
                    : s;
                return (switched, [Edit(copy.LanguageSet(switched.LanguageTag))]);

            case BotCallbackKind.Restart:
                return BeginOnboarding(s, copy, sources, editInPlace: true);

            case BotCallbackKind.Next:
                return s.OnboardingStep switch
                {
                    OnboardingStep.Sources =>
                        (s with { OnboardingStep = OnboardingStep.Categories },
                            CategoryPickerActions(s, copy, categories, editInPlace: true)),
                    OnboardingStep.Categories =>
                        (s with { OnboardingStep = OnboardingStep.Confirm },
                            [Edit(copy.ConfirmPrompt(s.LanguageTag),
                                [[(copy.ConfirmStep(s.LanguageTag), TelegramCallbackCodec.Confirm)],
                                  [(copy.RestartLabel(s.LanguageTag), TelegramCallbackCodec.Restart)]])]),
                    _ => (s, []),
                };

            case BotCallbackKind.CancelQuery:
                return s.PendingInput == PendingInputKind.Query
                    ? (s with { PendingInput = PendingInputKind.None }, [Edit(copy.QueryCancelled())])
                    : (s, []);

            case BotCallbackKind.Confirm:
                return s.OnboardingStep == OnboardingStep.Confirm
                    ? (s with
                    {
                        State = SubscriberState.Active,
                        OnboardingStep = OnboardingStep.Complete,
                    }, [Edit(copy.WelcomeActive(s.LanguageTag))])
                    : (s, []);

            case BotCallbackKind.SourceToggle
                when s.OnboardingStep == OnboardingStep.Sources
                    && SourceId.TryFrom(PlainString.From(callback.Argument), out var source)
                    && sources.Contains(source):
                var updatedSources = s with { Sources = Toggle(s.Sources, source) };
                return (updatedSources, SourcePickerActions(updatedSources, copy, sources, editInPlace: true));

            case BotCallbackKind.CategoryToggle
                when s.OnboardingStep == OnboardingStep.Categories
                    && int.TryParse(callback.Argument, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var categoryIndex)
                    && categoryIndex >= 0 && categoryIndex < categories.Count:
                var categorySlug = categories[categoryIndex];
                var updatedCategories = s with { Categories = Toggle(s.Categories, categorySlug) };
                return (updatedCategories, CategoryPickerActions(updatedCategories, copy, categories, editInPlace: true));

            default:
                return (s, []);
        }
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) BeginOnboarding(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        bool editInPlace)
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
        return (next, SourcePickerActions(next, copy, sources, editInPlace));
    }

    private static IReadOnlyList<BotAction> SourcePickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        bool editInPlace)
    {
        var keyboard = sources
            .Select(src => new[]
            {
                (Label: (s.Sources.Contains(src) ? "✅ " : "⬜ ") + src, CallbackData: TelegramCallbackCodec.Source(src)),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), TelegramCallbackCodec.Next)]);
        return [Picker(copy.SourcePickerPrompt(s.LanguageTag, sources.Count), keyboard, editInPlace)];
    }

    private static IReadOnlyList<BotAction> CategoryPickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<string> categories,
        bool editInPlace)
    {
        var keyboard = categories
            .Select((cat, index) => new[]
            {
                (Label: (s.Categories.Contains(cat) ? "✅ " : "⬜ ") + cat, CallbackData: TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(index)))),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), TelegramCallbackCodec.Next)]);
        return [Picker(copy.CategoryPickerPrompt(s.LanguageTag, categories.Count), keyboard, editInPlace)];
    }

    private static IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>> LanguageKeyboard(
        ITelegramCopyPack copy) =>
    [
        [(copy.LanguageName(LanguageTag.Arabic), TelegramCallbackCodec.Language(LanguageTag.Arabic))],
        [(copy.LanguageName(LanguageTag.English), TelegramCallbackCodec.Language(LanguageTag.English))],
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

    private static BotAction Message(string text, IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>>? keyboard = null) =>
        new(BotActionKind.SendMessage, text, keyboard);

    private static BotAction Edit(string text, IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>>? keyboard = null) =>
        new(BotActionKind.EditMessage, text, keyboard);

    private static BotAction Picker(
        string text,
        IReadOnlyList<IReadOnlyList<(string, TelegramCallbackData)>> keyboard,
        bool editInPlace) =>
        editInPlace
            ? new BotAction(BotActionKind.EditMessage, text, keyboard)
            : new BotAction(BotActionKind.SendMessage, text, keyboard);
}
