using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiServiceTests
{
    private const string SampleText = "Need VPN for the client project. Starting Monday.";

    private static AiService CreateSut(Mock<IAiProvider>? provider, string providerName = "Test", int timeoutSeconds = 5)
    {
        var services = new ServiceCollection();
        if (provider is not null)
        {
            services.AddKeyedSingleton<IAiProvider>(providerName, provider.Object);
        }

        var options = Options.Create(new AiOptions { Provider = providerName, TimeoutSeconds = timeoutSeconds });
        return new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), options, NullLogger<AiService>.Instance);
    }

    private static Mock<IAiProvider> ProviderReturning(string summary)
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);
        return provider;
    }

    [Fact]
    public async Task Valid_provider_output_is_returned_and_not_marked_as_fallback()
    {
        var result = await CreateSut(ProviderReturning("Needs VPN for a client project.")).SummarizeAsync(SampleText, 2);

        Assert.False(result.IsFallback);
        Assert.Equal("Test", result.Source);
        Assert.Equal("Needs VPN for a client project.", result.Value);
    }

    [Fact]
    public async Task Provider_exception_uses_the_rule_based_fallback()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("boom"));

        var result = await CreateSut(provider).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, result.Source);
        Assert.False(string.IsNullOrWhiteSpace(result.Value));
    }

    [Fact]
    public async Task Provider_that_exceeds_the_timeout_uses_the_fallback()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (AiRequest _, int _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return "never";
            });

        var result = await CreateSut(provider, timeoutSeconds: 1).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task Output_containing_markup_is_rejected_and_the_fallback_is_used()
    {
        var result = await CreateSut(ProviderReturning("<script>alert(1)</script>")).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
        Assert.DoesNotContain("<script>", result.Value);
    }

    [Fact]
    public async Task Unknown_provider_name_uses_the_fallback()
    {
        var result = await CreateSut(null, "DoesNotExist").SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task A_provider_only_receives_the_cleaned_text_and_the_sub_category()
    {
        var provider = ProviderReturning("Needs VPN.");
        AiRequest? seen = null;
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback((AiRequest request, int _, CancellationToken _) => seen = request)
            .ReturnsAsync("Needs VPN.");

        await CreateSut(provider).SummarizeAsync("Need\u200B VPN\u0000   today.", 2, "  VPN Access ");

        Assert.Equal(new AiRequest("Need VPN today.", "VPN Access"), seen);
    }

    [Fact]
    public async Task A_summary_with_more_lines_than_allowed_is_rejected()
    {
        var result = await CreateSut(ProviderReturning("One.\nTwo.\nThree.")).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task A_summary_that_is_too_long_is_rejected()
    {
        var result = await CreateSut(ProviderReturning(new string('a', 501))).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task A_check_with_a_tip_that_holds_markup_is_rejected()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(true, "<img src=x onerror=alert(1)>"));

        var result = await CreateSut(provider).CheckReasonAsync(SampleText);

        Assert.True(result.IsFallback);
        Assert.DoesNotContain("<img", result.Value.Tip);
    }

    [Fact]
    public async Task A_check_with_an_empty_tip_is_rejected()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(true, "  "));

        Assert.True((await CreateSut(provider).CheckReasonAsync(SampleText)).IsFallback);
    }

    [Fact]
    public async Task A_valid_check_is_returned_as_the_provider_answered()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(false, "Say which system you need."));

        var result = await CreateSut(provider).CheckReasonAsync(SampleText, "VPN Access");

        Assert.False(result.IsFallback);
        Assert.Equal(new ReasonCheck(false, "Say which system you need."), result.Value);
    }

    [Fact]
    public async Task A_failure_is_logged_without_the_request_text()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("secret-reason-text leaked here"));
        var logger = new CapturingLogger<AiService>();
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IAiProvider>("Test", provider.Object);
        var sut = new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), Options.Create(new AiOptions { Provider = "Test" }), logger);

        await sut.SummarizeAsync("secret-reason-text", 2);

        Assert.NotEmpty(logger.Messages);
        Assert.All(logger.Messages, message => Assert.DoesNotContain("secret-reason-text", message));
    }

    [Fact]
    public async Task A_provider_failure_logs_the_reason_it_gave_and_still_not_the_text()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AiProviderException("The Gemini API answered 429."));
        var logger = new CapturingLogger<AiService>();
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IAiProvider>("Test", provider.Object);
        var sut = new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), Options.Create(new AiOptions { Provider = "Test" }), logger);

        await sut.SummarizeAsync("secret-reason-text", 2);

        Assert.Contains(logger.Messages, message => message.Contains("answered 429"));
        Assert.All(logger.Messages, message => Assert.DoesNotContain("secret-reason-text", message));
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + " " + exception?.Message);
    }

    [Fact]
    public async Task Cancellation_requested_by_the_caller_is_not_swallowed()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateSut(provider).SummarizeAsync(SampleText, 2, null, source.Token));
    }

    private static readonly IntakeSubCategory[] Catalog =
    [
        new(1, "Hardware", "Faults with laptops.", HelpDesk.Api.Domain.Enums.FieldRule.Required, HelpDesk.Api.Domain.Enums.FieldRule.Required, false, false),
        new(6, "Password Reset & Account Unlock", "Locked out.", HelpDesk.Api.Domain.Enums.FieldRule.Hidden, HelpDesk.Api.Domain.Enums.FieldRule.Hidden, false, false),
    ];

    private static IntakeRequest Chat(params string[] userMessages) =>
        new(userMessages.Select(text => new IntakeMessage(true, text)).ToList(), Catalog, new DateOnly(2026, 12, 14));

    private static Mock<IAiProvider> ProviderAnswering(IntakeTurn turn)
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.IntakeTurnAsync(It.IsAny<IntakeRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(turn);
        return provider;
    }

    private static IntakeTurn GoodTurn(string reply = "Which laptop is it?", string? title = "Laptop will not boot") =>
        new(reply, 1, title, "It will not boot.", null, "Laptop", null, null, null, null);

    [Fact]
    public async Task A_good_intake_turn_is_returned_as_the_models()
    {
        var result = await CreateSut(ProviderAnswering(GoodTurn())).IntakeTurnAsync(Chat("My laptop will not boot"));

        Assert.False(result.IsFallback);
        Assert.Equal("Test", result.Source);
        Assert.Equal("Which laptop is it?", result.Value.Reply);
    }

    [Theory]
    [InlineData("Try <script>alert(1)</script>")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_intake_reply_that_is_empty_or_holds_markup_uses_the_fallback(string reply)
    {
        var result = await CreateSut(ProviderAnswering(GoodTurn(reply))).IntakeTurnAsync(Chat("My laptop will not boot"));

        Assert.True(result.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, result.Source);
        Assert.Equal(1, result.Value.SubCategoryId);
    }

    [Fact]
    public async Task A_draft_field_with_markup_or_far_too_long_uses_the_fallback()
    {
        var markup = await CreateSut(ProviderAnswering(GoodTurn(title: "<img src=x onerror=alert(1)>"))).IntakeTurnAsync(Chat("My laptop will not boot"));
        var tooLong = await CreateSut(ProviderAnswering(GoodTurn() with { Description = new string('d', 5000) })).IntakeTurnAsync(Chat("My laptop will not boot"));

        Assert.True(markup.IsFallback);
        Assert.True(tooLong.IsFallback);
    }

    [Fact]
    public async Task An_intake_provider_that_fails_or_times_out_uses_the_fallback()
    {
        var failing = new Mock<IAiProvider>();
        failing.Setup(p => p.IntakeTurnAsync(It.IsAny<IntakeRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("boom"));
        var slow = new Mock<IAiProvider>();
        slow.Setup(p => p.IntakeTurnAsync(It.IsAny<IntakeRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (IntakeRequest _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return GoodTurn();
            });

        Assert.True((await CreateSut(failing).IntakeTurnAsync(Chat("I forgot my password"))).IsFallback);
        Assert.True((await CreateSut(slow, timeoutSeconds: 1).IntakeTurnAsync(Chat("I forgot my password"))).IsFallback);
        Assert.Null(await Record.ExceptionAsync(() => CreateSut(null).IntakeTurnAsync(Chat("I forgot my password"))));
    }

    [Fact]
    public async Task The_provider_gets_cleaned_messages_and_only_the_last_twenty()
    {
        IntakeRequest? seen = null;
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.IntakeTurnAsync(It.IsAny<IntakeRequest>(), It.IsAny<CancellationToken>()))
            .Callback((IntakeRequest request, CancellationToken _) => seen = request)
            .ReturnsAsync(GoodTurn());
        var messages = Enumerable.Range(1, 25).Select(index => $"line\u200B {index}").Append("\u200B").ToArray();

        await CreateSut(provider).IntakeTurnAsync(Chat(messages));

        Assert.NotNull(seen);
        Assert.Equal(20, seen.Messages.Count);
        Assert.Equal("line 25", seen.Messages[^1].Text);
        Assert.DoesNotContain(seen.Messages, message => message.Text.Length == 0);
    }


    private static AssigneeExplainRequest Explain() => new(
        "Hardware",
        90,
        [new AssigneeFacts("Candidate A", 0, 0, 14, 4.6, true), new AssigneeFacts("Candidate B", 2, 1, 0, null, false)]);

    private static Mock<IAiProvider> ProviderExplaining(params string[] reasons)
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(reasons);
        return provider;
    }

    [Fact]
    public async Task Reasons_from_a_model_that_use_only_the_given_numbers_are_returned()
    {
        var result = await CreateSut(ProviderExplaining("A good fit: no open work and 14 similar requests resolved.", "2 open requests, 1 overdue.")).ExplainAssigneeChoiceAsync(Explain());

        Assert.False(result.IsFallback);
        Assert.Equal(2, result.Value.Count);
    }

    [Fact]
    public async Task A_reason_with_an_invented_number_sends_the_whole_answer_to_the_fallback()
    {
        var result = await CreateSut(ProviderExplaining("Has 9 years of experience.", "2 open requests.")).ExplainAssigneeChoiceAsync(Explain());

        Assert.True(result.IsFallback);
        Assert.Equal("No open requests, 14 similar requests resolved in 90 days, rated 4.6 on average.", result.Value[0]);
    }

    [Theory]
    [InlineData("Only one reason.")]
    [InlineData("<b>Bold</b> reason.", "Fine.")]
    [InlineData("", "Fine.")]
    public async Task A_wrong_number_of_reasons_markup_or_an_empty_reason_use_the_fallback(params string[] reasons)
    {
        var result = await CreateSut(ProviderExplaining(reasons)).ExplainAssigneeChoiceAsync(Explain());

        Assert.True(result.IsFallback);
        Assert.Equal(2, result.Value.Count);
    }

    private static ThreadRequest Thread(string text = "It still does not boot. Mail me on [EMAIL_1].") => new(
        "Laptop will not boot",
        "Black screen after the update.",
        "In Progress",
        "Hardware",
        [new ThreadMessage(ThreadVoice.Requester, "2026-12-01 09:00", text)]);

    private static Mock<IAiProvider> ProviderCatchingUp(params string[] lines)
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.CatchUpAsync(It.IsAny<ThreadRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(lines);
        return provider;
    }

    private static Mock<IAiProvider> ProviderDrafting(string reply)
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.DraftReplyAsync(It.IsAny<ReplyDraftRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(reply);
        return provider;
    }

    [Fact]
    public async Task Catch_up_lines_from_a_model_are_returned_when_they_are_plain_and_use_known_placeholders()
    {
        var result = await CreateSut(ProviderCatchingUp("The requester cannot boot it.", "Reach them on [EMAIL_1].")).CatchUpAsync(Thread());

        Assert.False(result.IsFallback);
        Assert.Equal(2, result.Value.Count);
    }

    [Theory]
    [InlineData("<b>Bold</b> line.")]
    [InlineData("Write to [EMAIL_7] now.")]
    [InlineData("Regards, [Your name]")]
    [InlineData("")]
    public async Task A_catch_up_line_with_markup_an_invented_placeholder_or_nothing_uses_the_fallback(string line)
    {
        var result = await CreateSut(ProviderCatchingUp("Fine line.", line)).CatchUpAsync(Thread());

        Assert.True(result.IsFallback);
        Assert.StartsWith("1 message so far", result.Value[0]);
    }

    [Fact]
    public async Task No_catch_up_lines_or_more_than_three_use_the_fallback()
    {
        Assert.True((await CreateSut(ProviderCatchingUp()).CatchUpAsync(Thread())).IsFallback);
        Assert.True((await CreateSut(ProviderCatchingUp("a.", "b.", "c.", "d.")).CatchUpAsync(Thread())).IsFallback);
        Assert.False((await CreateSut(ProviderCatchingUp("a.", "b.", "c.")).CatchUpAsync(Thread())).IsFallback);
    }

    [Fact]
    public async Task The_thread_is_cleaned_and_capped_before_a_provider_sees_it()
    {
        ThreadRequest? seen = null;
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.CatchUpAsync(It.IsAny<ThreadRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ThreadRequest request, CancellationToken _) => seen = request)
            .ReturnsAsync(["A line."]);
        var messages = Enumerable.Range(1, 40).Select(number => new ThreadMessage(ThreadVoice.Support, "2026-12-01 09:00", $"Message\u200B {number}\u0007")).ToList();
        messages.Add(new ThreadMessage(ThreadVoice.Support, "2026-12-01 09:00", "   "));

        await CreateSut(provider).CatchUpAsync(new ThreadRequest("T", "D", "New", "Hardware", messages));

        Assert.Equal(30, seen!.Messages.Count);
        Assert.Equal("Message 11", seen.Messages[0].Text);
        Assert.Equal("Message 40", seen.Messages[^1].Text);
    }

    [Fact]
    public async Task A_draft_from_a_model_is_returned_when_it_is_plain_and_uses_known_placeholders()
    {
        var result = await CreateSut(ProviderDrafting("Thanks. I will mail [EMAIL_1] today.")).DraftReplyAsync(new ReplyDraftRequest(Thread(), "say we will mail"));

        Assert.False(result.IsFallback);
        Assert.Equal("Thanks. I will mail [EMAIL_1] today.", result.Value);
    }

    [Fact]
    public async Task A_placeholder_from_the_staff_note_is_known_too()
    {
        var result = await CreateSut(ProviderDrafting("Thanks, [NAME_2] will call you.")).DraftReplyAsync(new ReplyDraftRequest(Thread("Hello"), "[NAME_2] will call"));

        Assert.False(result.IsFallback);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("Dear [Your name], thanks.")]
    [InlineData("Write to [EMAIL_9].")]
    [InlineData("")]
    public async Task A_draft_with_markup_an_invented_placeholder_or_nothing_uses_the_fallback(string reply)
    {
        var result = await CreateSut(ProviderDrafting(reply)).DraftReplyAsync(new ReplyDraftRequest(Thread(), "ask for a photo"));

        Assert.True(result.IsFallback);
        Assert.Equal("Thanks for your request. Please send us a photo.", result.Value);
    }

    [Fact]
    public async Task A_draft_over_the_length_limit_uses_the_fallback()
    {
        var result = await CreateSut(ProviderDrafting(new string('a', 1201))).DraftReplyAsync(new ReplyDraftRequest(Thread(), null));

        Assert.True(result.IsFallback);
        Assert.Equal(ThreadTemplates.GenericReply, result.Value);
    }

    [Fact]
    public async Task The_staff_note_is_cleaned_and_capped_and_a_blank_one_is_dropped()
    {
        var requests = new List<ReplyDraftRequest>();
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.DraftReplyAsync(It.IsAny<ReplyDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ReplyDraftRequest request, CancellationToken _) => requests.Add(request))
            .ReturnsAsync("A reply.");
        var sut = CreateSut(provider);

        await sut.DraftReplyAsync(new ReplyDraftRequest(Thread(), "ask\u200B " + new string('x', 400)));
        await sut.DraftReplyAsync(new ReplyDraftRequest(Thread(), "   "));

        Assert.Equal(300, requests[0].Hint!.Length);
        Assert.StartsWith("ask xxx", requests[0].Hint);
        Assert.Null(requests[1].Hint);
    }

    private static UrgencyRequest Urgency(string text = "My laptop will not start and my whole team is waiting.") => new(text, "Hardware");

    [Fact]
    public async Task Urgency_answers_from_a_model_are_returned_as_they_are()
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.ReadUrgencyAsync(It.IsAny<UrgencyRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UrgencyCues(true, true, false, false));

        var result = await CreateSut(provider).ReadUrgencyAsync(Urgency());

        Assert.False(result.IsFallback);
        Assert.Equal(new UrgencyCues(true, true, false, false), result.Value);
    }

    [Fact]
    public async Task The_urgency_text_is_cleaned_before_a_provider_sees_it()
    {
        UrgencyRequest? seen = null;
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.ReadUrgencyAsync(It.IsAny<UrgencyRequest>(), It.IsAny<CancellationToken>()))
            .Callback((UrgencyRequest request, CancellationToken _) => seen = request)
            .ReturnsAsync(new UrgencyCues(false, false, false, false));

        await CreateSut(provider).ReadUrgencyAsync(Urgency("Cannot​ work  now" + new string('x', 5000)));

        Assert.StartsWith("Cannot work now", seen!.Text);
        Assert.Equal(4000, seen.Text.Length);
    }

    [Fact]
    public async Task A_failing_urgency_provider_falls_back_to_the_phrases_in_the_text()
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.ReadUrgencyAsync(It.IsAny<UrgencyRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AiProviderException("boom"));

        var result = await CreateSut(provider).ReadUrgencyAsync(Urgency());

        Assert.True(result.IsFallback);
        Assert.Equal(new UrgencyCues(false, true, false, false), result.Value);
    }

    [Fact]
    public async Task A_failing_provider_still_gives_reasons()
    {
        var provider = new Mock<IAiProvider>();
        provider.Setup(p => p.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("boom"));

        var result = await CreateSut(provider).ExplainAssigneeChoiceAsync(Explain());

        Assert.True(result.IsFallback);
        Assert.Equal(2, result.Value.Count);
    }
}
