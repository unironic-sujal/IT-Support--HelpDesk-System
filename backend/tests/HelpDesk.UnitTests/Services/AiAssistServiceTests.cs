using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AiAssistServiceTests
{
    private const int Vpn = 7;

    private static AiResult<string> Summary(string value, bool fallback = false) => new(value, fallback, fallback ? RuleBasedAiProvider.Name : "Test");

    private static AiResult<ReasonCheck> Check(bool clear, string tip, bool fallback = false) =>
        new(new ReasonCheck(clear, tip), fallback, fallback ? RuleBasedAiProvider.Name : "Test");

    private static async Task<(AiAssistService Sut, Mock<IAiService> Ai)> CreateAsync()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        return (new AiAssistService(host.Db, ai.Object), ai);
    }

    [Fact]
    public async Task A_clear_reason_is_returned_with_the_ai_suggestion_label()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.CheckReasonAsync("Client migration, on site.", "VPN Access", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Check(true, "The reason looks clear."));

        var result = await sut.CheckReasonAsync(new CheckReasonDto("Client migration, on site.", Vpn), CancellationToken.None);

        Assert.Equal(new ReasonCheckDto(true, true, "The reason looks clear.", "AI suggestion"), result);
    }

    [Fact]
    public async Task A_reason_that_needs_work_comes_back_with_the_tip()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.CheckReasonAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Check(false, "Say which system you need."));

        var result = await sut.CheckReasonAsync(new CheckReasonDto("need vpn", Vpn), CancellationToken.None);

        Assert.True(result.Available);
        Assert.False(result.IsClear);
        Assert.Equal("Say which system you need.", result.Tip);
    }

    [Fact]
    public async Task When_the_ai_fails_no_result_is_shown()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.CheckReasonAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Check(true, "The reason looks clear.", fallback: true));

        var result = await sut.CheckReasonAsync(new CheckReasonDto("anything", Vpn), CancellationToken.None);

        Assert.Equal(new ReasonCheckDto(false, null, null, "AI suggestion"), result);
    }

    [Fact]
    public async Task The_summary_is_the_ai_text_trimmed()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.SummarizeAsync("Long reason about a client migration.", 2, "VPN Access", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Summary("  Client migration on site.\nNeeds staging access.  "));

        var summary = await sut.SummariseReasonAsync("Long reason about a client migration.", "VPN Access", CancellationToken.None);

        Assert.Equal("Client migration on site.\nNeeds staging access.", summary);
    }

    [Fact]
    public async Task When_the_ai_fails_there_is_no_summary()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Summary("Whatever the fallback made.", fallback: true));

        Assert.Null(await sut.SummariseReasonAsync("A reason for the manager.", "VPN Access", CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task No_reason_means_no_summary_and_no_ai_call(string? reason)
    {
        var (sut, ai) = await CreateAsync();

        Assert.Null(await sut.SummariseReasonAsync(reason, "VPN Access", CancellationToken.None));
        ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_summary_that_only_repeats_the_reason_is_left_out()
    {
        var (sut, ai) = await CreateAsync();
        ai.Setup(item => item.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Summary("Client project that needs the internal systems"));

        Assert.Null(await sut.SummariseReasonAsync("Client project that needs the internal systems.", "VPN Access", CancellationToken.None));
    }

    [Fact]
    public async Task Names_and_addresses_in_a_reason_never_reach_the_ai_and_come_back_in_what_it_says()
    {
        var (sut, ai) = await CreateAsync();
        string? sent = null;
        ai.Setup(item => item.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string text, int _, string? _, CancellationToken _) => sent = text)
            .ReturnsAsync(Summary("[NAME_1] needs the client network. Contact [EMAIL_1]."));

        var summary = await sut.SummariseReasonAsync("Ravi Requester needs the client network, mail ravi@example.com.", "VPN Access", CancellationToken.None);

        Assert.Equal("[NAME_1] needs the client network, mail [EMAIL_1].", sent);
        Assert.Equal("Ravi Requester needs the client network. Contact ravi@example.com.", summary);
    }

    [Fact]
    public async Task A_reason_check_is_redacted_too_and_the_tip_is_restored()
    {
        var (sut, ai) = await CreateAsync();
        string? sent = null;
        ai.Setup(item => item.CheckReasonAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string text, string? _, CancellationToken _) => sent = text)
            .ReturnsAsync(Check(false, "Say why [NAME_1] needs it."));

        var result = await sut.CheckReasonAsync(new CheckReasonDto("Sam Assignee asked me to set it up.", Vpn), CancellationToken.None);

        Assert.Equal("[NAME_1] asked me to set it up.", sent);
        Assert.Equal("Say why Sam Assignee needs it.", result.Tip);
    }
}
