using MostaqlK.Telegram.Core;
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

    private static SubscriberSnapshot Subscriber(
        SubscriberState state = SubscriberState.Active,
        IReadOnlySet<SourceId>? sources = null,
        IReadOnlySet<string>? categories = null,
        OnboardingStep step = OnboardingStep.Complete) =>
        new(Chat(), "Test", LanguageTag.English, state, step,
            sources ?? new HashSet<SourceId>(), categories ?? new HashSet<string>(StringComparer.Ordinal),
            PendingInputKind.None, 1);

    private static CachedProject Project(
        string source = "mostaql",
        string category = "design",
        IReadOnlyList<string>? skills = null) =>
        new(Src(source), "42", "Build me an app", "Desc", category,
            "$100", "100", "500", "USD", 3, "3 days", "4.9",
            CanonicalProjectUrl.From(PlainString.From("https://example.com/project/42-build-me-an-app")), null, skills ?? ["design"]);

    // ---------- ProjectMatchPolicy ----------

    [Fact]
    public void Match_EmptyPrefs_MatchesEverything()
    {
        Assert.True(ProjectMatchPolicy.Matches(Subscriber(), Project()));
    }

    [Fact]
    public void Match_SourceFilter_ExcludesOtherSources()
    {
        var sub = Subscriber(sources: new HashSet<SourceId> { Src("mostaql") });
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(source: "mostaql")));
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(source: "nafezly")));
    }

    [Fact]
    public void Match_CategoryFilter_MatchesSlugOrSkill()
    {
        var sub = Subscriber(categories: new HashSet<string>(StringComparer.Ordinal) { "writing" });
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(category: "design", skills: ["design"])));
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "writing", skills: [])));
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "other", skills: ["writing"])));
    }

    [Fact]
    public void Match_NonActive_NeverMatches()
    {
        Assert.False(ProjectMatchPolicy.Matches(
            Subscriber(SubscriberState.Paused), Project()));
        Assert.False(ProjectMatchPolicy.Matches(
            Subscriber(SubscriberState.Onboarding), Project()));
    }

    // ---------- DeliverySchedulerPolicy ----------

    [Fact]
    public void Retry_HonorsRetryAfter()
    {
        var now = DateTimeOffset.UtcNow;
        var next = DeliverySchedulerPolicy.NextRetryAt(now, 1, retryAfterSeconds: 120);
        Assert.True(next >= now.AddSeconds(120));
        Assert.True(next <= now.AddSeconds(120 * 1.25 + 1));
    }

    [Fact]
    public void Retry_BackoffGrowsExponentially()
    {
        var now = DateTimeOffset.UtcNow;
        var d1 = DeliverySchedulerPolicy.NextRetryAt(now, 1) - now;
        var d3 = DeliverySchedulerPolicy.NextRetryAt(now, 3) - now;
        Assert.True(d3 > d1);
    }

    [Fact]
    public void Retry_IsDeterministic()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            DeliverySchedulerPolicy.NextRetryAt(now, 2),
            DeliverySchedulerPolicy.NextRetryAt(now, 2));
    }

    // ---------- SentenceExcerptExtractor ----------

    [Fact]
    public void Excerpt_KeepsTwoSentences()
    {
        var result = SentenceExcerptExtractor.Extract("First sentence. Second sentence. Third.", 2);
        Assert.Contains("First sentence.", result);
        Assert.Contains("Second sentence.", result);
        Assert.DoesNotContain("Third", result);
    }

    [Fact]
    public void Excerpt_DoesNotSplitDecimals()
    {
        var result = SentenceExcerptExtractor.Extract("Budget is 3.5 million. Done.", 1);
        Assert.Contains("3.5", result);
    }

    [Fact]
    public void Excerpt_HandlesArabicQuestionMark()
    {
        var result = SentenceExcerptExtractor.Extract("هل هذا جيد؟ نعم.", 1);
        Assert.Contains("جيد؟", result);
    }

    // ---------- TelegramHtmlEscaper ----------

    [Fact]
    public void Escaper_EscapesHtmlAndIsolates()
    {
        var escaped = TelegramHtmlEscaper.Escape("<b>&\"");
        Assert.DoesNotContain("<b>", escaped);
        var isolated = TelegramHtmlEscaper.Isolate("text");
        Assert.StartsWith("⁨", isolated);
        Assert.EndsWith("⁩", isolated);
    }

    // ---------- TelegramMessageFormatter ----------

    [Fact]
    public void Format_WithinCap_AndBalanced()
    {
        var html = TelegramMessageFormatter.Format(Project(), TelegramMessageProfile.StandardCard, Copy, LanguageTag.English);
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
        Assert.Contains("<b>", html);
        Assert.Contains("</b>", html);
        Assert.Contains("https://example.com/project/42-build-me-an-app", html);
    }

    [Fact]
    public void Format_UnavailableField_OmitsLine()
    {
        var support = new Dictionary<TelegramProjectField, FieldSupport> { [TelegramProjectField.Budget] = FieldSupport.Unavailable };
        var html = TelegramMessageFormatter.Format(Project(), TelegramMessageProfile.StandardCard, Copy, LanguageTag.English, support);
        Assert.DoesNotContain("Budget", html);
        Assert.DoesNotContain("100 - 500", html);
    }

    [Fact]
    public void Format_FullButAbsent_RendersPlaceholder()
    {
        var project = Project() with { BudgetText = null, BudgetMin = null, BudgetMax = null };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English);
        Assert.Contains("Budget", html);
    }

    [Fact]
    public void Format_HugeDescription_StillFits()
    {
        var project = Project() with { Description = new string('x', 20000) };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English);
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
    }

    [Fact]
    public void Format_EscapesTitle()
    {
        var project = Project() with { Title = "<script>alert(1)</script>" };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, LanguageTag.English);
        Assert.DoesNotContain("<script>", html);
    }

    // ---------- OnboardingStateMachine ----------

    [Fact]
    public void Onboarding_Start_ShowsSourcePicker()
    {
        var (next, actions) = OnboardingStateMachine.Reduce(
            Subscriber(state: SubscriberState.Blocked),
            new BotInput(Chat(1), TelegramBotCommand.Start, null, null),
            Copy, [Src("mostaql"), Src("nafezly")], ["design"]);
        Assert.Equal(SubscriberState.Onboarding, next.State);
        Assert.Equal(OnboardingStep.Sources, next.OnboardingStep);
        Assert.Single(actions);
        Assert.NotNull(actions[0].Keyboard);
    }

    [Fact]
    public void Onboarding_CallbackFlow_ReachesActive()
    {
        var sub = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (s1, _) = OnboardingStateMachine.Reduce(
            sub, new BotInput(Chat(1), null, BotCb("tg:src:mostaql"), null), Copy, [Src("mostaql")], ["design"]);
        Assert.Contains(Src("mostaql"), s1.Sources);

        var (s2, _) = OnboardingStateMachine.Reduce(
            s1 with { OnboardingStep = OnboardingStep.Sources },
            new BotInput(Chat(1), null, BotCb("tg:next"), null), Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(OnboardingStep.Categories, s2.OnboardingStep);

        var (s3, _) = OnboardingStateMachine.Reduce(
            s2 with { OnboardingStep = OnboardingStep.Categories },
            new BotInput(Chat(1), null, BotCb("tg:next"), null), Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(OnboardingStep.Confirm, s3.OnboardingStep);

        var (s4, _) = OnboardingStateMachine.Reduce(
            s3, new BotInput(Chat(1), null, BotCb("tg:ok"), null), Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(SubscriberState.Active, s4.State);
        Assert.Equal(OnboardingStep.Complete, s4.OnboardingStep);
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
        Assert.Equal(expected, TelegramBotCommands.Parse(token));

    // ---------- TelegramCallbackCodec ----------

    [Fact]
    public void CallbackCodec_RoundTripsEveryKind()
    {
        Assert.Equal(new BotCallback(BotCallbackKind.Next, string.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Next));
        Assert.Equal(new BotCallback(BotCallbackKind.Confirm, string.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Confirm));
        Assert.Equal(new BotCallback(BotCallbackKind.Restart, string.Empty),
            TelegramCallbackCodec.Parse(TelegramCallbackCodec.Restart));

        var source = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Source(Src("mostaql")));
        Assert.Equal(BotCallbackKind.SourceToggle, source.Kind);
        Assert.Equal("mostaql", source.Argument);

        var category = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(2))));
        Assert.Equal(BotCallbackKind.CategoryToggle, category.Kind);
        Assert.Equal("2", category.Argument);

        var lang = TelegramCallbackCodec.Parse(TelegramCallbackCodec.Language(LanguageTag.Arabic));
        Assert.Equal(BotCallbackKind.LanguageSwitch, lang.Kind);
        Assert.Equal(TelegramLanguages.WireValue(LanguageTag.Arabic), lang.Argument);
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
            Assert.Equal(info.Command, TelegramBotCommands.Parse("/" + info.WireName));
            Assert.Equal(info.Command, TelegramBotCommands.Parse("/" + info.WireName + "@SomeBot"));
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

    // ---------- Edit-in-place message sequences ----------

    [Fact]
    public void CallbackToggle_EditsPickerMessage_InsteadOfSendingNew()
    {
        var onboarding = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (_, actions) = OnboardingStateMachine.Reduce(
            onboarding, new BotInput(Chat(1), null, BotCb("tg:src:mostaql"), null),
            Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(BotActionKind.EditMessage, actions[0].Kind);
        Assert.NotNull(actions[0].Keyboard);
    }

    [Fact]
    public void ConfirmCallback_EditsPromptIntoWelcome()
    {
        var confirm = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Confirm);
        var (_, actions) = OnboardingStateMachine.Reduce(
            confirm, new BotInput(Chat(1), null, BotCb("tg:ok"), null),
            Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(BotActionKind.EditMessage, actions[0].Kind);
        Assert.Null(actions[0].Keyboard);
    }

    [Fact]
    public void SlashCommand_StillSendsNewMessage()
    {
        var (_, actions) = OnboardingStateMachine.Reduce(
            Subscriber(state: SubscriberState.Blocked),
            new BotInput(Chat(1), TelegramBotCommand.Start, null, null),
            Copy, [Src("mostaql")], ["design"]);
        Assert.Equal(BotActionKind.SendMessage, actions[0].Kind);
    }
}
