using MostaqlK.Core.Conventions;
using MostaqlK.Core.Sources;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Localization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>Ring 1: pure Core — zero I/O, deterministic.</summary>
public sealed class CorePolicyTests
{
    private static readonly ITelegramCopyPack Copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

    private static TelegramChatId Chat(long id = 12345) => TelegramChatId.From(PlainLong.From(id));
    private static TelegramCallbackData Cb(string wire) => TelegramCallbackData.From(PlainString.From(wire));
    private static BotCallback BotCb(string wire) => TelegramCallbackCodec.Parse(Cb(wire));
    private static SourceId Src(string wire) => SourceId.From(PlainString.From(wire));
    private static NonEmptyString Ne(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString Ps(string value) => PlainString.From(value);

    private static SubscriberSnapshot Subscriber(
        SubscriberState state = SubscriberState.Active,
        IReadOnlySet<SourceId>? sources = null,
        IReadOnlySet<NonEmptyString>? categories = null,
        OnboardingStep step = OnboardingStep.Complete,
        LanguageTag? language = null,
        PendingInputKind pendingInput = PendingInputKind.None) =>
        new(Chat(), Ne("Test"), language ?? LanguageTag.English, state, step,
            sources ?? new HashSet<SourceId>(), categories ?? new HashSet<NonEmptyString>(),
            pendingInput, PositiveLong.From(PlainLong.From(1)));

    private static CachedProject Project(
        string source = "mostaql",
        string category = "design",
        IReadOnlyList<string>? skills = null,
        CurrencyPlacement placement = CurrencyPlacement.Suffix,
        string? budgetText = "$100",
        string? budgetMin = "100",
        string? budgetMax = "500",
        BudgetShapeKind budgetShape = BudgetShapeKind.Unknown,
        DurationShapeKind durationShape = DurationShapeKind.Unknown,
        ClientIdentityState clientIdentityState = ClientIdentityState.Unknown) =>
        new(Src(source),
            SiteProjectId.From(PlainLong.From(42)),
            ProjectTitle.From(Ps("Build me an app")),
            Ps("Desc"),
            Ps(category),
            budgetText is null ? null : Ps(budgetText),
            budgetMin is null ? null : Ps(budgetMin),
            budgetMax is null ? null : Ps(budgetMax),
            CurrencyIso.Usd,
            ProposalCount.From(PlainInt.From(3)),
            Ps("3 days"),
            Ps("4.9"),
            CanonicalProjectUrl.From(Ps("https://example.com/project/42-build-me-an-app")),
            PublishedAtUtc: null,
            (skills ?? ["design"]).Select(s => SkillName.From(Ps(s))).ToArray(),
            CurrencyPlacement: placement,
            BudgetShape: budgetShape,
            DurationShape: durationShape,
            ClientIdentityState: clientIdentityState);

    // ---------- ProjectMatchPolicy ----------

    [Fact]
    public void Match_EmptyPrefs_MatchesEverything()
    {
        Assert.True(ProjectMatchPolicy.Matches(Subscriber(), Project()).Value);
    }

    [Fact]
    public void Match_SourceFilter_ExcludesOtherSources()
    {
        var sub = Subscriber(sources: new HashSet<SourceId> { Src("mostaql") });
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(source: "mostaql")).Value);
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(source: "nafezly")).Value);
    }

    [Fact]
    public void Match_CategoryFilter_MatchesSlugOrSkill()
    {
        var sub = Subscriber(categories: new HashSet<NonEmptyString> { Ne("writing") });
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(category: "design", skills: ["design"])).Value);
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "writing", skills: [])).Value);
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "other", skills: ["writing"])).Value);
    }

    [Fact]
    public void Match_NonActive_NeverMatches()
    {
        Assert.False(ProjectMatchPolicy.Matches(Subscriber(SubscriberState.Paused), Project()).Value);
        Assert.False(ProjectMatchPolicy.Matches(Subscriber(SubscriberState.Onboarding), Project()).Value);
    }

    // ---------- DeliverySchedulerPolicy ----------

    [Fact]
    public void Retry_HonorsRetryAfter()
    {
        var now = UtcInstant.From(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var next = DeliverySchedulerPolicy.NextRetryAt(
            now, NonNegativeInt.From(PlainInt.From(1)), PositiveInt.From(PlainInt.From(120)));
        Assert.True(next.Value >= now.Value.AddSeconds(120));
        Assert.True(next.Value <= now.Value.AddSeconds(120 * 1.25 + 1));
    }

    [Fact]
    public void Retry_BackoffGrowsExponentially()
    {
        var now = UtcInstant.From(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var d1 = DeliverySchedulerPolicy.NextRetryAt(now, NonNegativeInt.From(PlainInt.From(1))).Value - now.Value;
        var d3 = DeliverySchedulerPolicy.NextRetryAt(now, NonNegativeInt.From(PlainInt.From(3))).Value - now.Value;
        Assert.True(d3 > d1);
    }

    [Fact]
    public void Retry_IsDeterministic()
    {
        var now = UtcInstant.From(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(
            DeliverySchedulerPolicy.NextRetryAt(now, NonNegativeInt.From(PlainInt.From(2))),
            DeliverySchedulerPolicy.NextRetryAt(now, NonNegativeInt.From(PlainInt.From(2))));
    }

    // ---------- SentenceExcerptExtractor ----------

    [Fact]
    public void Excerpt_KeepsTwoSentences()
    {
        var result = SentenceExcerptExtractor.Extract(
            Ps("First sentence. Second sentence. Third."), PositiveInt.From(PlainInt.From(2))).Value;
        Assert.Contains("First sentence.", result);
        Assert.Contains("Second sentence.", result);
        Assert.DoesNotContain("Third", result);
    }

    [Fact]
    public void Excerpt_DoesNotSplitDecimals()
    {
        var result = SentenceExcerptExtractor.Extract(
            Ps("Budget is 3.5 million. Done."), PositiveInt.From(PlainInt.From(1))).Value;
        Assert.Contains("3.5", result);
    }

    [Fact]
    public void Excerpt_HandlesArabicAndAsciiQuestionMark()
    {
        var ar = SentenceExcerptExtractor.Extract(
            Ps("هل هذا جيد؟ نعم."), PositiveInt.From(PlainInt.From(1))).Value;
        Assert.Contains("جيد؟", ar);

        var en = SentenceExcerptExtractor.Extract(
            Ps("Is this good? Yes."), PositiveInt.From(PlainInt.From(1))).Value;
        Assert.Contains("good?", en);
        Assert.DoesNotContain("Yes", en);
    }

    // ---------- TelegramHtmlEscaper ----------

    [Fact]
    public void Escaper_EscapesHtmlAndIsolates()
    {
        var escaped = TelegramHtmlEscaper.Escape(Ps("<b>&\"")).Value;
        Assert.DoesNotContain("<b>", escaped);
        var isolated = TelegramHtmlEscaper.Isolate(Ps("text")).Value;
        Assert.StartsWith("⁨", isolated);
        Assert.EndsWith("⁩", isolated);
    }

    // ---------- TelegramMessageFormatter ----------

    [Fact]
    public void Format_WithinCap_AndBalanced()
    {
        var html = TelegramMessageFormatter.Format(
            Project(), TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
        Assert.Contains("<b>", html);
        Assert.Contains("</b>", html);
        Assert.Contains("https://example.com/project/42-build-me-an-app", html);
    }

    [Fact]
    public void Format_UnavailableField_OmitsLine()
    {
        var support = new Dictionary<TelegramProjectField, FieldSupport>
        {
            [TelegramProjectField.Budget] = FieldSupport.Unavailable,
        };
        var html = TelegramMessageFormatter.Format(
            Project(), TelegramMessageProfile.StandardCard, Copy, LanguageTag.English, support).Value;
        Assert.DoesNotContain("Budget", html);
        Assert.DoesNotContain("100 - 500", html);
    }

    [Fact]
    public void Format_FullButAbsent_RendersSharedPlaceholder()
    {
        var project = Project(budgetText: null, budgetMin: null, budgetMax: null);
        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.Contains("Budget", html);
        Assert.Contains(Placeholder.Unknown, html);
    }

    [Fact]
    public void Format_HonorsCurrencyPlacement_AndBudgetMaxOnly()
    {
        var prefix = Project(placement: CurrencyPlacement.Prefix, budgetText: null, budgetMin: "100", budgetMax: "500");
        var prefixHtml = TelegramMessageFormatter.Format(
            prefix, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.Contains("USD 100 - 500", prefixHtml);

        var maxOnly = Project(placement: CurrencyPlacement.Suffix, budgetText: null, budgetMin: null, budgetMax: "750");
        var maxOnlyHtml = TelegramMessageFormatter.Format(
            maxOnly, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.Contains("750 USD", maxOnlyHtml);
    }

    [Fact]
    public void Format_RendersMedallionV16HonestLabels()
    {
        var project = Project(
            budgetText: null,
            budgetMin: null,
            budgetMax: null,
            budgetShape: BudgetShapeKind.Unset,
            durationShape: DurationShapeKind.Unset,
            clientIdentityState: ClientIdentityState.AuthGated);
        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.Contains(Copy.BudgetUnset(LanguageTag.English), html);
        Assert.Contains(Copy.DurationUnset(LanguageTag.English), html);
        Assert.Contains(Copy.ClientAuthGated(LanguageTag.English), html);
    }

    [Fact]
    public void Format_HugeDescription_StillFits()
    {
        var project = Project() with { Description = Ps(new string('x', 20000)) };
        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
    }

    [Fact]
    public void Format_EscapesTitle()
    {
        var project = Project() with { Title = ProjectTitle.From(Ps("<script>alert(1)</script>")) };
        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English).Value;
        Assert.DoesNotContain("<script>", html);
    }

    // ---------- OnboardingStateMachine ----------

    [Fact]
    public void Onboarding_Start_ShowsSourcePicker()
    {
        var (next, actions) = OnboardingStateMachine.Reduce(
            Subscriber(state: SubscriberState.Blocked),
            new BotInput(Chat(1), TelegramBotCommand.Start, null, null),
            Copy, [Src("mostaql"), Src("nafezly")], [Ne("design")]);
        Assert.Equal(SubscriberState.Onboarding, next.State);
        Assert.Equal(OnboardingStep.Sources, next.OnboardingStep);
        Assert.Single(actions);
        Assert.NotNull(actions[0].Keyboard);
    }

    [Fact]
    public void Onboarding_CallbackFlow_ReachesActive_WithConfirmSummary()
    {
        var sub = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (s1, _) = OnboardingStateMachine.Reduce(
            sub, new BotInput(Chat(1), null, BotCb("tg:src:mostaql"), null), Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Contains(Src("mostaql"), s1.Sources);

        var (s2, _) = OnboardingStateMachine.Reduce(
            s1 with { OnboardingStep = OnboardingStep.Sources },
            new BotInput(Chat(1), null, BotCb("tg:next"), null), Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Equal(OnboardingStep.Categories, s2.OnboardingStep);

        var srcLabels = new Dictionary<SourceId, NonEmptyString> { [Src("mostaql")] = Ne("Mostaql Localized") };
        var (s3, confirmActions) = OnboardingStateMachine.Reduce(
            s2 with { OnboardingStep = OnboardingStep.Categories },
            new BotInput(Chat(1), null, BotCb("tg:next"), null), Copy, [Src("mostaql")], [Ne("design")],
            srcLabels);
        Assert.Equal(OnboardingStep.Confirm, s3.OnboardingStep);
        Assert.Contains("Mostaql Localized", confirmActions[0].Text.Value);

        var (s4, _) = OnboardingStateMachine.Reduce(
            s3, new BotInput(Chat(1), null, BotCb("tg:ok"), null), Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Equal(SubscriberState.Active, s4.State);
        Assert.Equal(OnboardingStep.Complete, s4.OnboardingStep);
    }

    [Fact]
    public void LanguageSwitch_UsesNewLanguagePack()
    {
        var englishUser = Subscriber(language: LanguageTag.English);
        var (switched, actions) = OnboardingStateMachine.Reduce(
            englishUser,
            new BotInput(Chat(1), null, BotCb("tg:lang:ar"), null),
            Copy, [], []);
        Assert.Equal(LanguageTag.Arabic, switched.LanguageTag);
        var arCopy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.Arabic);
        Assert.Equal(arCopy.LanguageSet(LanguageTag.Arabic), actions[0].Text.Value);
    }

    [Fact]
    public void CancelQuery_ClearsPendingAndEmitsNotice()
    {
        var pending = Subscriber(pendingInput: PendingInputKind.Query);
        var (next, actions) = OnboardingStateMachine.Reduce(
            pending,
            new BotInput(Chat(1), null, BotCb("tg:cancelq"), null),
            Copy, [], []);
        Assert.Equal(PendingInputKind.None, next.PendingInput);
        Assert.Single(actions);
        Assert.Equal(Copy.QueryCancelled(), actions[0].Text.Value);
    }

    [Fact]
    public void CategoryPicker_PaginatesLargeLists()
    {
        var categories = Enumerable.Range(0, 25).Select(i => Ne($"cat-{i}")).ToArray();
        var sub = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (_, actions) = OnboardingStateMachine.Reduce(
            sub, new BotInput(Chat(1), null, BotCb("tg:next"), null), Copy, [], categories);
        var rows = actions[0].Keyboard!;
        // 10 category rows + 1 nav row + 1 Next row = 12 rows (never all 25 buttons at once).
        Assert.Equal(12, rows.Count);
        Assert.Contains(rows[^2], b => b.CallbackData == TelegramCallbackCodec.CategoryPage(NonNegativeInt.From(PlainInt.From(1))));
    }

    [Fact]
    public void Commands_PauseResumeStop()
    {
        var active = Subscriber();
        var (paused, _) = OnboardingStateMachine.Reduce(
            active, new BotInput(Chat(1), TelegramBotCommand.Pause, null, null), Copy, [], []);
        Assert.Equal(SubscriberState.Paused, paused.State);
        var (resumed, _) = OnboardingStateMachine.Reduce(
            paused, new BotInput(Chat(1), TelegramBotCommand.Resume, null, null), Copy, [], []);
        Assert.Equal(SubscriberState.Active, resumed.State);
    }

    [Fact]
    public void UnknownCommand_ReturnsHelpAction()
    {
        var (_, actions) = OnboardingStateMachine.Reduce(
            Subscriber(), new BotInput(Chat(1), TelegramBotCommand.Unknown, null, null), Copy, [], []);
        Assert.Single(actions);
        Assert.Equal(BotActionKind.SendMessage, actions[0].Kind);
    }

    // ---------- TelegramBotCommands ----------

    [Theory]
    [InlineData("/start", TelegramBotCommand.Start)]
    [InlineData("/START", TelegramBotCommand.Start)]
    [InlineData("/start@MyBot", TelegramBotCommand.Start)]
    [InlineData("/prefs@other_bot", TelegramBotCommand.Prefs)]
    [InlineData("/lang", TelegramBotCommand.Lang)]
    [InlineData("/pause", TelegramBotCommand.Pause)]
    [InlineData("/resume", TelegramBotCommand.Resume)]
    [InlineData("/stop", TelegramBotCommand.Stop)]
    [InlineData("/help", TelegramBotCommand.Help)]
    [InlineData("start", TelegramBotCommand.Start)]
    [InlineData("/bogus", TelegramBotCommand.Unknown)]
    [InlineData("/startx", TelegramBotCommand.Unknown)]
    [InlineData("", TelegramBotCommand.Unknown)]
    [InlineData(null, TelegramBotCommand.Unknown)]
    public void CommandParser_ClosedSet(string? token, TelegramBotCommand expected) =>
        Assert.Equal(expected, TelegramBotCommands.Parse(token is null ? null : Ps(token)));

    // ---------- TelegramCallbackCodec ----------

    [Fact]
    public void CallbackCodec_RoundTripsEveryKind()
    {
        Assert.Equal(new BotCallback(BotCallbackKind.Next, PlainString.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Next));
        Assert.Equal(new BotCallback(BotCallbackKind.Confirm, PlainString.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Confirm));
        Assert.Equal(new BotCallback(BotCallbackKind.Restart, PlainString.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Restart));

        var source = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Source(Src("mostaql")));
        Assert.Equal(BotCallbackKind.SourceToggle, source.Kind);
        Assert.Equal("mostaql", source.Argument.Value);

        var category = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(2))));
        Assert.Equal(BotCallbackKind.CategoryToggle, category.Kind);
        Assert.Equal("2", category.Argument.Value);

        var page = TelegramCallbackCodec.Parse(TelegramCallbackCodec.CategoryPage(NonNegativeInt.From(PlainInt.From(3))));
        Assert.Equal(BotCallbackKind.CategoryPage, page.Kind);
        Assert.Equal("3", page.Argument.Value);

        var lang = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Language(LanguageTag.Arabic));
        Assert.Equal(BotCallbackKind.LanguageSwitch, lang.Kind);
        Assert.Equal(TelegramLanguages.WireValue(LanguageTag.Arabic).Value, lang.Argument.Value);
    }

    [Fact]
    public void CallbackCodec_UnknownWire_MapsToUnknown()
    {
        Assert.Equal(BotCallbackKind.Unknown, TelegramCallbackCodec.Parse(Cb("tg:bogus")).Kind);
        Assert.Equal(BotCallbackKind.Unknown, TelegramCallbackCodec.Parse(Cb("other:next")).Kind);
        Assert.Equal(BotCallbackKind.Unknown, TelegramCallbackCodec.Parse(Cb("tg:srcx:mostaql")).Kind);
    }

    // ---------- Command catalog (setMyCommands single origin) ----------

    [Fact]
    public void CommandCatalog_CoversEveryCommand_ExactlyOnce()
    {
        var registrable = Enum.GetValues<TelegramBotCommand>()
            .Where(c => c != TelegramBotCommand.Unknown)
            .ToHashSet();
        var covered = TelegramBotCommands.Catalog.Select(i => i.Command).ToHashSet();
        Assert.Equal(registrable, covered);
        Assert.Equal(TelegramBotCommands.Catalog.Count, TelegramBotCommands.Catalog.Select(i => i.Command).Distinct().Count());
    }

    [Fact]
    public void CommandCatalog_WireNames_ParseBackToTheirCommand()
    {
        foreach (var info in TelegramBotCommands.Catalog)
        {
            Assert.Equal(info.Command, TelegramBotCommands.Parse(Ps("/" + info.WireName.Value)));
            Assert.Equal(info.Command, TelegramBotCommands.Parse(Ps("/" + info.WireName.Value + "@SomeBot")));
        }
    }

    [Fact]
    public void CommandDescriptions_NonEmpty_ForEveryCatalogCommand_AndLanguage()
    {
        foreach (var language in new[] { LanguageTag.Arabic, LanguageTag.English })
        {
            var copy = BuiltInTelegramCopyPacks.Resolve(language);
            foreach (var info in TelegramBotCommands.Catalog)
            {
                Assert.False(string.IsNullOrWhiteSpace(copy.CommandDescription(info.Command)));
            }
        }
    }

    [Fact]
    public void CallbackToggle_EditsPickerMessage_InsteadOfSendingNew()
    {
        var onboarding = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (_, actions) = OnboardingStateMachine.Reduce(
            onboarding, new BotInput(Chat(1), null, BotCb("tg:src:mostaql"), null),
            Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Equal(BotActionKind.EditMessage, actions[0].Kind);
        Assert.NotNull(actions[0].Keyboard);
    }

    [Fact]
    public void ConfirmCallback_EditsPromptIntoWelcome()
    {
        var confirm = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Confirm);
        var (_, actions) = OnboardingStateMachine.Reduce(
            confirm, new BotInput(Chat(1), null, BotCb("tg:ok"), null),
            Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Equal(BotActionKind.EditMessage, actions[0].Kind);
        Assert.Null(actions[0].Keyboard);
    }

    [Fact]
    public void SlashCommand_StillSendsNewMessage()
    {
        var (_, actions) = OnboardingStateMachine.Reduce(
            Subscriber(state: SubscriberState.Blocked),
            new BotInput(Chat(1), TelegramBotCommand.Start, null, null),
            Copy, [Src("mostaql")], [Ne("design")]);
        Assert.Equal(BotActionKind.SendMessage, actions[0].Kind);
    }
}
