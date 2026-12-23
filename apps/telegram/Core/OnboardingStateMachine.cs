using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure onboarding + command state machine (Ring 1: zero I/O). Maps
/// (snapshot, input) → (new snapshot, actions). All user-visible strings come from
/// <see cref="ITelegramCopyPack"/> — this file contains no literals.
/// Commands arrive as raw tokens parsed by <see cref="TelegramBotCommands"/>;
/// callbacks arrive as <see cref="TelegramCallbackData"/> decoded by
/// <see cref="TelegramCallbackCodec"/> — the machine switches on closed enums only.
/// Wizard: <c>/start</c> → sources picker → categories picker → confirm → active.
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
        if (input.Command is not null)
        {
            return ReduceCommand(
                subscriber, TelegramBotCommands.Parse(input.Command), copy, availableSources);
        }

        if (input.CallbackData is { } callbackData)
        {
            return ReduceCallback(
                subscriber, TelegramCallbackCodec.Parse(callbackData), copy, availableSources, availableCategories);
        }

        return (subscriber, []);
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
                return BeginOnboarding(s, copy, sources);
            case TelegramBotCommand.Prefs:
                return s.State is SubscriberState.Active or SubscriberState.Paused
                    ? BeginOnboarding(s, copy, sources)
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
        switch (callback.Kind)
        {
            case BotCallbackKind.LanguageSwitch:
                var switched = TelegramLanguages.ParseSupported(callback.Argument) is { } lang
                    ? s with { LanguageTag = lang }
                    : s;
                return (switched, [Message(copy.LanguageSet(switched.LanguageTag))]);

            case BotCallbackKind.Restart:
                return BeginOnboarding(s, copy, sources);

            case BotCallbackKind.Next:
                return s.OnboardingStep switch
                {
                    OnboardingStep.Sources =>
                        (s with { OnboardingStep = OnboardingStep.Categories },
                            CategoryPickerActions(s, copy, categories)),
                    OnboardingStep.Categories =>
                        (s with { OnboardingStep = OnboardingStep.Confirm },
                            [Message(copy.ConfirmPrompt(s.LanguageTag),
                                [[(copy.ConfirmStep(s.LanguageTag), TelegramCallbackCodec.Confirm)],
                                  [(copy.RestartLabel(s.LanguageTag), TelegramCallbackCodec.Restart)]])]),
                    _ => (s, []),
                };

            case BotCallbackKind.Confirm:
                return s.OnboardingStep == OnboardingStep.Confirm
                    ? (s with
                    {
                        State = SubscriberState.Active,
                        OnboardingStep = OnboardingStep.Complete,
                    }, [Message(copy.WelcomeActive(s.LanguageTag))])
                    : (s, []);

            case BotCallbackKind.SourceToggle
                when s.OnboardingStep == OnboardingStep.Sources
                    && SourceId.TryFrom(PlainString.From(callback.Argument), out var source)
                    && sources.Contains(source):
                var updatedSources = s with { Sources = Toggle(s.Sources, source) };
                return (updatedSources, SourcePickerActions(updatedSources, copy, sources));

            case BotCallbackKind.CategoryToggle
                when s.OnboardingStep == OnboardingStep.Categories
                    && categories.Contains(callback.Argument, StringComparer.Ordinal):
                var updatedCategories = s with { Categories = Toggle(s.Categories, callback.Argument) };
                return (updatedCategories, CategoryPickerActions(updatedCategories, copy, categories));

            default:
                return (s, []);
        }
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
                (Label: (s.Sources.Contains(src) ? "✅ " : "⬜ ") + src, CallbackData: TelegramCallbackCodec.Source(src)),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), TelegramCallbackCodec.Next)]);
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
                (Label: (s.Categories.Contains(cat) ? "✅ " : "⬜ ") + cat, CallbackData: TelegramCallbackCodec.Category(cat)),
            })
            .ToList();
        keyboard.Add([(copy.NextStep(s.LanguageTag), TelegramCallbackCodec.Next)]);
        return [Message(copy.CategoryPickerPrompt(s.LanguageTag, categories.Count), keyboard)];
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
}
