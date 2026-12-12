using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ApprovalStartTests
{
    private const int AccountAccess = 5;

    [Fact]
    public async Task A_vpn_request_waits_for_approval_with_no_assignee_and_a_stopped_sla_clock()
    {
        var host = await CreateAsync();

        var created = await host.RaiseVpnAsync();

        Assert.Equal(RequestStatus.BlockedWaitingForApproval, created.Status);
        Assert.Equal(HoldReason.Approval, created.HoldReason);
        Assert.Null(created.AssigneeName);
        Assert.Equal(SlaState.Paused, created.Sla.State);
        Assert.Null(created.Sla.DueAt);
        Assert.Equal(new DateOnly(2026, 12, 7), created.VpnStartDate);
        Assert.Equal(3, created.VpnDurationMonths);
        Assert.Equal("Client project that needs the internal systems.", created.VpnReason);
        Assert.Null(created.VpnExpiryDate);
    }

    [Fact]
    public async Task The_approver_is_the_requesters_reporting_manager_and_is_recorded_with_the_time()
    {
        var host = await CreateAsync();

        var created = await host.RaiseVpnAsync(Ravi);

        var approval = await host.Db.RequestApprovals.SingleAsync();
        Assert.Equal(Meera, approval.ApproverId);
        Assert.Equal(ApproverType.ReportingManager, approval.ApproverType);
        Assert.Equal(ApprovalKind.SubCategoryApproval, approval.Kind);
        Assert.Equal(ApprovalDecision.Pending, approval.Decision);
        Assert.Equal(host.Clock.GetUtcNow(), approval.RequestedAt);
        Assert.Equal("Meera Manager", created.Approval!.ApproverName);
        Assert.Equal(ApprovalDecision.Pending, created.Approval.Decision);
    }

    [Fact]
    public async Task A_later_change_of_manager_does_not_move_the_open_approval()
    {
        var host = await CreateAsync();
        await host.RaiseVpnAsync(Ravi);

        (await host.Db.Users.SingleAsync(user => user.Id == Ravi)).ReportingManagerId = Asha;
        await host.Db.SaveChangesAsync();

        Assert.Equal(Meera, (await host.Db.RequestApprovals.SingleAsync()).ApproverId);
    }

    [Fact]
    public async Task Without_a_reporting_manager_an_admin_decides()
    {
        var host = await CreateAsync();

        var created = await host.RaiseVpnAsync(Priya);

        var approval = await host.Db.RequestApprovals.SingleAsync();
        Assert.Equal(Asha, approval.ApproverId);
        Assert.Equal(ApproverType.AdminFallback, approval.ApproverType);
        Assert.Equal("Asha Admin", created.Approval!.ApproverName);
    }

    [Fact]
    public async Task An_inactive_manager_counts_as_no_manager()
    {
        var host = await CreateAsync();
        (await host.Db.Users.SingleAsync(user => user.Id == Meera)).IsActive = false;
        await host.Db.SaveChangesAsync();

        await host.RaiseVpnAsync(Ravi);

        Assert.Equal(ApproverType.AdminFallback, (await host.Db.RequestApprovals.SingleAsync()).ApproverType);
    }

    [Fact]
    public async Task With_no_manager_and_no_admin_the_request_is_refused_and_nothing_is_saved()
    {
        var host = await CreateAsync();
        (await host.Db.Users.SingleAsync(user => user.Id == Asha)).IsActive = false;
        await host.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() => host.RaiseVpnAsync(Priya));

        Assert.Empty(host.Db.Requests);
        Assert.Empty(host.Db.RequestApprovals);
    }

    [Fact]
    public async Task The_history_shows_the_automation_holding_the_request_and_asking_the_approver()
    {
        var host = await CreateAsync();
        var created = await host.RaiseVpnAsync();

        var history = await host.Requests.GetHistoryAsync(Ravi, Roles.Requester, created.Id, default);

        Assert.Equal(
            new[] { HistoryEventType.Created, HistoryEventType.StatusChanged, HistoryEventType.ApprovalRequested },
            history.Select(item => item.EventType));
        Assert.Equal("System", history[1].ActorName);
        Assert.Equal("Approval", history[1].Reason);
        Assert.Equal("Meera Manager", history[2].NewValue);
    }

    [Fact]
    public async Task Account_and_access_follows_the_same_flow_with_no_vpn_fields()
    {
        var host = await CreateAsync();

        var created = await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Need the finance share", "I need access to the shared finance folder.", AccountAccess, null, null, "Finance share", 3, new DateOnly(2026, 12, 7), "ignored"),
            default);

        Assert.Equal(RequestStatus.BlockedWaitingForApproval, created.Status);
        Assert.Equal("Finance share", created.TargetSystem);
        Assert.Null(created.VpnStartDate);
        Assert.Null(created.VpnDurationMonths);
        Assert.Null(created.VpnReason);
        Assert.Equal(Meera, (await host.Db.RequestApprovals.SingleAsync()).ApproverId);
    }

    [Fact]
    public async Task A_request_that_needs_no_approval_has_no_approval_and_a_running_clock()
    {
        var host = await CreateAsync();

        var id = await host.RaiseHardwareAsync();

        Assert.Empty(host.Db.RequestApprovals);
        Assert.NotNull((await host.Db.Requests.SingleAsync(item => item.Id == id)).SlaDueAt);
    }

    [Fact]
    public async Task The_approver_can_open_the_request_but_another_requester_gets_not_found()
    {
        var host = await CreateAsync();
        var created = await host.RaiseVpnAsync(Ravi);

        var asApprover = await host.Requests.GetByIdAsync(Meera, Roles.Requester, created.Id, default);

        Assert.Equal(created.Id, asApprover.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => host.Requests.GetByIdAsync(Priya, Roles.Requester, created.Id, default));
        Assert.Equal(created.Id, (await host.Requests.GetByIdAsync(Asha, Roles.Admin, created.Id, default)).Id);
    }

    [Fact]
    public async Task The_requester_is_told_it_was_sent_for_approval_and_the_manager_gets_who_dates_and_reason_with_a_link()
    {
        var host = await CreateAsync();

        var created = await host.RaiseVpnAsync(Ravi);

        Assert.Equal(new[] { "SentForApproval", "ApprovalRequested" }, host.Outbox.Sent.Select(email => email.Event));
        var toRequester = host.Outbox.Sent.Single(email => email.RecipientId == Ravi).Message;
        Assert.Contains("sent for approval", toRequester.Subject);

        var toManager = host.Outbox.Sent.Single(email => email.RecipientId == Meera).Message;
        Assert.Contains("Ravi Requester", toManager.HtmlBody);
        Assert.Contains("7 Dec 2026", toManager.HtmlBody);
        Assert.Contains("3 months", toManager.HtmlBody);
        Assert.Contains("6 Mar 2027", toManager.HtmlBody);
        Assert.Contains("Client project that needs the internal systems.", toManager.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{created.Id}", toManager.HtmlBody);
        Assert.DoesNotContain(host.Outbox.Sent, email => email.Event is "Created" or "Assigned" or "NoAssignee");
    }

    [Fact]
    public async Task Without_a_manager_every_admin_gets_the_approval_email()
    {
        var host = await CreateAsync();

        await host.RaiseVpnAsync(Priya);

        Assert.Equal(1, host.Outbox.Sent.Count(email => email.Event == "ApprovalRequested" && email.RecipientId == Asha));
        Assert.DoesNotContain(host.Outbox.Sent, email => email.Event == "ApprovalRequested" && email.RecipientId == Priya);
    }
}
