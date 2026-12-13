using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ApprovalSummaryTests
{
    private static void AiAnswers(WorkflowTestHost host, string summary) =>
        host.Ai
            .Setup(ai => ai.SummarizeAsync(It.IsAny<string>(), 2, "VPN Access", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResult<string>(summary, false, "Test"));

    [Fact]
    public async Task The_summary_is_saved_with_the_approval_and_shown_beside_the_original_reason()
    {
        var host = await CreateAsync();
        AiAnswers(host, "Works at the client site.\nNeeds the internal systems.");

        var created = await host.RaiseVpnAsync();

        var approval = await host.Db.RequestApprovals.SingleAsync();
        Assert.Equal("Works at the client site.\nNeeds the internal systems.", approval.AiSummary);
        Assert.Equal("Works at the client site.\nNeeds the internal systems.", created.Approval!.AiSummary);
        Assert.Equal("Client project that needs the internal systems.", created.VpnReason);
    }

    [Fact]
    public async Task The_ai_is_asked_only_for_the_reason_and_the_sub_category()
    {
        var host = await CreateAsync();
        AiAnswers(host, "Works at the client site.");

        await host.RaiseVpnAsync();

        host.Ai.Verify(
            ai => ai.SummarizeAsync("Client project that needs the internal systems.", 2, "VPN Access", It.IsAny<CancellationToken>()),
            Times.Once);
        host.Ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_manager_email_carries_the_summary_and_the_original_details()
    {
        var host = await CreateAsync();
        AiAnswers(host, "Works at the client site.");

        await host.RaiseVpnAsync();

        var email = host.Outbox.Sent.Single(item => item.Event == "ApprovalRequested" && item.RecipientId == Meera);
        Assert.Contains("Works at the client site.", email.Message.HtmlBody);
        Assert.Contains("Summary (AI-generated)", email.Message.HtmlBody);
        Assert.Contains("Client project that needs the internal systems.", email.Message.HtmlBody);
    }

    [Fact]
    public async Task When_the_ai_fails_the_request_still_goes_for_approval_without_a_summary()
    {
        var host = await CreateAsync();

        var created = await host.RaiseVpnAsync();

        Assert.Null((await host.Db.RequestApprovals.SingleAsync()).AiSummary);
        Assert.Null(created.Approval!.AiSummary);
        var email = host.Outbox.Sent.Single(item => item.Event == "ApprovalRequested" && item.RecipientId == Meera);
        Assert.DoesNotContain("AI-generated", email.Message.HtmlBody);
        Assert.Contains("Client project that needs the internal systems.", email.Message.HtmlBody);
    }

    [Fact]
    public async Task A_request_that_needs_no_vpn_details_never_calls_the_ai()
    {
        var host = await CreateAsync();

        await host.Requests.CreateAsync(
            Ravi,
            new HelpDesk.Api.Dtos.CreateRequestDto("Laptop will not boot", "It shows a black screen after the update.", 1, null, null, null),
            CancellationToken.None);

        host.Ai.VerifyNoOtherCalls();
    }
}
