using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ApprovalDecisionTests
{
    private const int Vpn = 7;

    private static async Task LinkAsync(WorkflowTestHost host, int assigneeId, params int[] subCategoryIds)
    {
        foreach (var subCategoryId in subCategoryIds.Length == 0 ? [Vpn, 1] : subCategoryIds)
        {
            host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = assigneeId, SubCategoryId = subCategoryId, CreatedAt = host.Clock.GetUtcNow() });
        }

        await host.Db.SaveChangesAsync();
    }

    private static Task<RequestDetailDto> ApproveAsync(WorkflowTestHost host, int id, int actor = Meera, string role = Roles.Requester, string? reason = null) =>
        host.Approvals.ApproveAsync(actor, role, id, new ApproveRequestDto(reason, null), default);

    private static Task<RequestDetailDto> RejectAsync(WorkflowTestHost host, int id, int actor = Meera, string role = Roles.Requester, string reason = "Not needed for this project.") =>
        host.Approvals.RejectAsync(actor, role, id, new RejectRequestDto(reason, null), default);

    private static Task<RequestDetailDto> HoldForApprovalAsync(WorkflowTestHost host, int id, string? note, int actor = Sam, string role = Roles.Assignee) =>
        host.Workflow.ChangeStatusAsync(actor, role, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, note, null), default);

    private static async Task<int> RaiseVpnAsync(WorkflowTestHost host, int requester = Ravi)
    {
        var created = await host.RaiseVpnAsync(requester);
        host.Outbox.Sent.Clear();
        return created.Id;
    }

    [Fact]
    public async Task Approving_records_the_decision_assigns_an_assignee_and_starts_the_work()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);
        host.Clock.Advance(TimeSpan.FromHours(2));

        var detail = await ApproveAsync(host, id, reason: "Fine for the project.");

        Assert.Equal(RequestStatus.InProgress, detail.Status);
        Assert.Null(detail.HoldReason);
        Assert.Equal("Sam Assignee", detail.AssigneeName);
        Assert.Equal(SlaState.OnTrack, detail.Sla.State);
        Assert.NotNull(detail.Sla.DueAt);
        Assert.Equal(ApprovalDecision.Approved, detail.Approval!.Decision);
        Assert.Equal("Meera Manager", detail.Approval.DecidedByName);
        Assert.Equal("Fine for the project.", detail.Approval.DecisionReason);
        Assert.Equal(host.Clock.GetUtcNow(), detail.Approval.DecidedAt);
    }

    [Fact]
    public async Task The_history_shows_the_decision_the_automatic_assignment_and_the_new_status_in_order()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        await ApproveAsync(host, id);

        var history = await host.Requests.GetHistoryAsync(Asha, Roles.Admin, id, default);
        Assert.Equal(
            new[]
            {
                HistoryEventType.Created,
                HistoryEventType.StatusChanged,
                HistoryEventType.ApprovalRequested,
                HistoryEventType.Approved,
                HistoryEventType.Assigned,
                HistoryEventType.StatusChanged,
            },
            history.Select(item => item.EventType));
        Assert.Equal("Meera Manager", history[3].ActorName);
        Assert.Equal("System", history[5].ActorName);
        Assert.Equal("BlockedWaitingForApproval", history[5].OldValue);
        Assert.Equal("InProgress", history[5].NewValue);
    }

    [Fact]
    public async Task With_no_assignee_available_the_request_moves_to_new_the_approval_stays_and_the_admins_are_told()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        var detail = await ApproveAsync(host, id);

        Assert.Equal(RequestStatus.New, detail.Status);
        Assert.Null(detail.AssigneeName);
        Assert.Equal(ApprovalDecision.Approved, detail.Approval!.Decision);
        Assert.NotNull(detail.Sla.DueAt);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "NoAssignee" && email.RecipientId == Asha);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "Approved" && email.RecipientId == Ravi);
    }

    [Fact]
    public async Task An_approval_tells_the_requester_and_the_new_assignee_once_each()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        await ApproveAsync(host, id, reason: "Fine for the project.");

        var toRequester = host.Outbox.Sent.Where(email => email.RecipientId == Ravi).ToList();
        var approved = Assert.Single(toRequester);
        Assert.Equal("Approved", approved.Event);
        Assert.Contains("approved", approved.Message.Subject);
        Assert.Contains("Sam Assignee", approved.Message.HtmlBody);
        Assert.Contains("Fine for the project.", approved.Message.HtmlBody);

        var toAssignee = Assert.Single(host.Outbox.Sent, email => email.RecipientId == Sam);
        Assert.Equal("Assigned", toAssignee.Event);
        Assert.DoesNotContain(host.Outbox.Sent, email => email.Event == "NoAssignee");
    }

    [Fact]
    public async Task An_admin_can_approve_a_request_that_belongs_to_a_manager()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        var detail = await ApproveAsync(host, id, Asha, Roles.Admin);

        Assert.Equal("Asha Admin", detail.Approval!.DecidedByName);
        Assert.Equal(RequestStatus.InProgress, detail.Status);
    }

    [Fact]
    public async Task Rejecting_closes_the_request_with_the_reason_visible_to_the_requester_and_no_assignee()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        var detail = await RejectAsync(host, id, reason: "Contractors use the guest network.");

        Assert.Equal(RequestStatus.Resolved, detail.Status);
        Assert.Null(detail.AssigneeName);
        Assert.Equal(ApprovalDecision.Rejected, detail.Approval!.Decision);
        Assert.Equal("Contractors use the guest network.", detail.Approval.DecisionReason);
        Assert.NotNull(detail.ResolvedAt);
        Assert.Null(detail.VpnExpiryDate);

        var comments = await host.Comments.ListAsync(Ravi, Roles.Requester, id, default);
        var comment = Assert.Single(comments);
        Assert.Equal("Contractors use the guest network.", comment.Body);
        Assert.Equal("Meera Manager", comment.AuthorName);
        Assert.False(comment.IsInternal);
    }

    [Fact]
    public async Task A_rejection_emails_the_requester_the_reason_and_says_it_cannot_be_reopened()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        await RejectAsync(host, id, reason: "Contractors use the guest network.");

        var email = Assert.Single(host.Outbox.Sent);
        Assert.Equal("Rejected", email.Event);
        Assert.Equal(Ravi, email.RecipientId);
        Assert.Contains("rejected", email.Message.Subject);
        Assert.Contains("Contractors use the guest network.", email.Message.HtmlBody);
        Assert.Contains("cannot be reopened", email.Message.HtmlBody);
    }

    [Fact]
    public async Task A_rejected_request_cannot_be_reopened_by_the_requester_or_an_admin()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);
        await RejectAsync(host, id);

        var asRequester = await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("I still need it.", null), default));
        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Asha, Roles.Admin, id, new ReopenRequestDto("I still need it.", null), default));

        Assert.Contains("Raise a new request", asRequester.Message);
        var detail = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);
        Assert.DoesNotContain(RequestAction.Reopen, detail.Actions);
    }

    [Fact]
    public async Task Nobody_approves_or_rejects_their_own_request_and_nothing_is_written()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);
        var historyBefore = await host.Db.RequestHistories.CountAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => ApproveAsync(host, id, Ravi));
        await Assert.ThrowsAsync<ForbiddenException>(() => RejectAsync(host, id, Ravi));

        Assert.Equal(ApprovalDecision.Pending, (await host.Db.RequestApprovals.SingleAsync()).Decision);
        Assert.Equal(historyBefore, await host.Db.RequestHistories.CountAsync());
        Assert.Empty(host.Outbox.Sent);
    }

    [Fact]
    public async Task Someone_who_is_not_the_approver_or_an_admin_gets_not_found()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        await Assert.ThrowsAsync<NotFoundException>(() => ApproveAsync(host, id, Priya));
        await Assert.ThrowsAsync<NotFoundException>(() => RejectAsync(host, id, Sam, Roles.Assignee));
        await Assert.ThrowsAsync<NotFoundException>(() => ApproveAsync(host, 9999, Asha, Roles.Admin));

        Assert.Equal(ApprovalDecision.Pending, (await host.Db.RequestApprovals.SingleAsync()).Decision);
    }

    [Fact]
    public async Task A_second_decision_is_refused_with_409_and_leaves_the_first_in_place()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);
        await ApproveAsync(host, id);

        await Assert.ThrowsAsync<ConflictException>(() => ApproveAsync(host, id, Asha, Roles.Admin));
        await Assert.ThrowsAsync<ConflictException>(() => RejectAsync(host, id));

        var approval = await host.Db.RequestApprovals.SingleAsync();
        Assert.Equal(ApprovalDecision.Approved, approval.Decision);
        Assert.Equal(Meera, approval.DecidedById);
        Assert.Equal(RequestStatus.InProgress, (await host.Db.Requests.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_stranger_is_told_not_found_even_after_the_request_was_decided()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);
        await RejectAsync(host, id);

        await Assert.ThrowsAsync<NotFoundException>(() => ApproveAsync(host, id, Priya));
    }

    [Fact]
    public async Task The_approver_can_read_the_request_but_not_reply_or_reopen_it()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);
        await ApproveAsync(host, id);
        await host.ResolveAsync(id);

        var detail = await host.Requests.GetByIdAsync(Meera, Roles.Requester, id, default);
        Assert.DoesNotContain(RequestAction.Reopen, detail.Actions);
        Assert.DoesNotContain(RequestAction.Comment, detail.Actions);
        Assert.Contains(RequestAction.Comment, (await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default)).Actions);

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Comments.AddAsync(Meera, Roles.Requester, id, new AddCommentDto("Hello", false), default));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            host.Workflow.ReopenAsync(Meera, Roles.Requester, id, new ReopenRequestDto("Not fixed.", null), default));
        Assert.NotEmpty(await host.Comments.ListAsync(Meera, Roles.Requester, id, default));
    }

    [Fact]
    public async Task The_detail_offers_approve_and_reject_only_to_whoever_may_decide_while_it_is_pending()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        Assert.Contains(RequestAction.Approve, (await host.Requests.GetByIdAsync(Meera, Roles.Requester, id, default)).Actions);
        Assert.Contains(RequestAction.Reject, (await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default)).Actions);
        Assert.DoesNotContain(RequestAction.Approve, (await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default)).Actions);

        await ApproveAsync(host, id);

        Assert.DoesNotContain(RequestAction.Approve, (await host.Requests.GetByIdAsync(Meera, Roles.Requester, id, default)).Actions);
        Assert.DoesNotContain(RequestAction.Reject, (await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default)).Actions);
    }

    [Fact]
    public async Task A_managers_pending_list_holds_only_what_waits_for_them_oldest_first()
    {
        var host = await CreateAsync();
        var first = await RaiseVpnAsync(host);
        host.Clock.Advance(TimeSpan.FromHours(1));
        var second = await RaiseVpnAsync(host);
        await RaiseVpnAsync(host, Priya);

        var forMeera = await host.Approvals.GetPendingAsync(Meera, Roles.Requester, default);
        var forPriya = await host.Approvals.GetPendingAsync(Priya, Roles.Requester, default);
        var forRavi = await host.Approvals.GetPendingAsync(Ravi, Roles.Requester, default);

        Assert.Equal(new[] { first, second }, forMeera.Select(item => item.RequestId));
        Assert.Empty(forPriya);
        Assert.Empty(forRavi);

        var card = forMeera[0];
        Assert.Equal("Ravi Requester", card.RequesterName);
        Assert.Equal("VPN Access", card.SubCategory);
        Assert.Equal(new DateOnly(2026, 12, 7), card.VpnStartDate);
        Assert.Equal(3, card.VpnDurationMonths);
        Assert.Equal(new DateOnly(2027, 3, 6), card.VpnEndDate);
        Assert.Equal("Client project that needs the internal systems.", card.Justification);
        Assert.Equal(ApproverType.ReportingManager, card.ApproverType);
    }

    [Fact]
    public async Task An_admin_sees_every_pending_approval_including_those_without_a_manager_but_never_their_own()
    {
        var host = await CreateAsync();
        var viaManager = await RaiseVpnAsync(host);
        var viaAdmin = await RaiseVpnAsync(host, Priya);

        var forAdmin = await host.Approvals.GetPendingAsync(Asha, Roles.Admin, default);

        Assert.Equal(new[] { viaManager, viaAdmin }, forAdmin.Select(item => item.RequestId));
    }

    [Fact]
    public async Task A_decided_request_leaves_the_pending_list_and_the_count_goes_down()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);
        await RaiseVpnAsync(host);

        Assert.Equal(2, (await host.Approvals.GetSummaryAsync(Meera, Roles.Requester, default)).PendingCount);
        await ApproveAsync(host, id);

        var summary = await host.Approvals.GetSummaryAsync(Meera, Roles.Requester, default);
        Assert.Equal(1, summary.PendingCount);
        Assert.Equal(2, summary.ReminderAfterWorkingDays);
        Assert.DoesNotContain(id, (await host.Approvals.GetPendingAsync(Meera, Roles.Requester, default)).Select(item => item.RequestId));
    }

    [Fact]
    public async Task The_pending_approvals_screen_is_for_managers_and_admins()
    {
        var host = await CreateAsync();

        Assert.True((await host.Approvals.GetSummaryAsync(Meera, Roles.Requester, default)).CanApprove);
        Assert.True((await host.Approvals.GetSummaryAsync(Asha, Roles.Admin, default)).CanApprove);
        Assert.False((await host.Approvals.GetSummaryAsync(Priya, Roles.Requester, default)).CanApprove);
        Assert.False((await host.Approvals.GetSummaryAsync(Sam, Roles.Assignee, default)).CanApprove);
    }

    [Fact]
    public async Task Resolving_an_approved_vpn_request_saves_the_expiry_one_day_before_the_months_end()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);
        await ApproveAsync(host, id);

        var detail = await host.ResolveAsync(id);

        Assert.Equal(new DateOnly(2027, 3, 6), detail.VpnExpiryDate);
        var history = await host.Requests.GetHistoryAsync(Ravi, Roles.Requester, id, default);
        Assert.Contains(history, item => item.EventType == HistoryEventType.VpnExpirySet && item.NewValue == "2027-03-06");
    }

    [Fact]
    public async Task A_request_that_is_not_vpn_gets_no_expiry_when_resolved()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        var detail = await host.ResolveAsync(id);

        Assert.Null(detail.VpnExpiryDate);
        Assert.DoesNotContain(host.Db.RequestHistories, item => item.EventType == HistoryEventType.VpnExpirySet);
    }

    [Fact]
    public async Task An_admin_assigning_an_approved_request_waiting_in_new_starts_it()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);
        await ApproveAsync(host, id);
        Assert.Equal(RequestStatus.New, (await host.Db.Requests.SingleAsync()).Status);

        var detail = await host.Workflow.AssignAsync(Asha, Roles.Admin, id, new AssignRequestDto(Sam, null), default);

        Assert.Equal(RequestStatus.InProgress, detail.Status);
        Assert.Equal("Sam Assignee", detail.AssigneeName);
        var history = await host.Requests.GetHistoryAsync(Asha, Roles.Admin, id, default);
        Assert.Equal(HistoryEventType.StatusChanged, history[^1].EventType);
        Assert.Equal("Asha Admin", history[^1].ActorName);
    }

    [Fact]
    public async Task An_unapproved_new_request_stays_new_when_an_admin_assigns_it()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(assigneeId: null);

        var detail = await host.Workflow.AssignAsync(Asha, Roles.Admin, id, new AssignRequestDto(Sam, null), default);

        Assert.Equal(RequestStatus.New, detail.Status);
    }

    [Fact]
    public async Task What_the_assignee_wrote_is_kept_on_the_approval_with_who_asked_and_is_in_the_conversation_as_the_hold_message()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        var held = await HoldForApprovalAsync(host, id, "  Needs a licence for the CAD tool.  ");

        Assert.Equal("Needs a licence for the CAD tool.", held.Approval!.RequestNote);
        Assert.Equal("Sam Assignee", held.Approval.RequestedByName);
        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.OnHold, comment.Kind);
        Assert.Equal(HoldReason.Approval, comment.HoldReason);
        Assert.Equal("Needs a licence for the CAD tool.", comment.Body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task A_hold_for_approval_without_words_keeps_no_note_but_still_says_who_asked(string? note)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        var held = await HoldForApprovalAsync(host, id, note);

        Assert.Null(held.Approval!.RequestNote);
        Assert.Equal("Sam Assignee", held.Approval.RequestedByName);
        Assert.Empty(await host.Db.RequestComments.ToListAsync());
    }

    [Fact]
    public async Task An_approval_the_sub_category_asked_for_has_no_asker_and_no_note()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        var detail = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);

        Assert.Null(detail.Approval!.RequestedByName);
        Assert.Null(detail.Approval.RequestNote);
    }

    [Fact]
    public async Task The_pending_list_tells_the_approver_what_the_assignee_wrote()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await HoldForApprovalAsync(host, id, "Needs a licence.");

        var pending = Assert.Single(await host.Approvals.GetPendingAsync(Asha, Roles.Admin, default));

        Assert.Equal("Needs a licence.", pending.RequestNote);
        Assert.Equal("Sam Assignee", pending.RequestedByAssigneeName);
    }

    [Fact]
    public async Task The_pending_list_names_whoever_put_the_request_on_hold_and_not_the_current_assignee()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await HoldForApprovalAsync(host, id, "Checked with the vendor.", Asha, Roles.Admin);

        var pending = Assert.Single(await host.Approvals.GetPendingAsync(Asha, Roles.Admin, default));
        Assert.Equal("Asha Admin", pending.RequestedByAssigneeName);
    }

    [Fact]
    public async Task An_approval_with_a_note_puts_the_note_in_the_conversation_as_an_approval()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        await ApproveAsync(host, id, reason: "  Fine for the project.  ");

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.Approval, comment.Kind);
        Assert.Equal(Meera, comment.AuthorId);
        Assert.Equal("Fine for the project.", comment.Body);
        Assert.False(comment.IsInternal);
        Assert.Null(comment.HoldReason);
        var seenByRequester = await host.Comments.ListAsync(Ravi, Roles.Requester, id, default);
        Assert.Equal("Meera Manager", Assert.Single(seenByRequester).AuthorName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task An_approval_without_a_note_leaves_the_conversation_alone(string? note)
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        var id = await RaiseVpnAsync(host);

        await ApproveAsync(host, id, reason: note);

        Assert.Empty(await host.Db.RequestComments.ToListAsync());
    }

    [Fact]
    public async Task The_note_on_approving_an_assignees_hold_is_in_the_conversation_for_the_requester_and_the_assignee()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await HoldForApprovalAsync(host, id, null);

        await ApproveAsync(host, id, Asha, Roles.Admin, "Go ahead, the budget is cleared.");

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.Approval, comment.Kind);
        Assert.Equal(Asha, comment.AuthorId);
        Assert.Single(await host.Comments.ListAsync(Ravi, Roles.Requester, id, default));
        Assert.Single(await host.Comments.ListAsync(Sam, Roles.Assignee, id, default));
    }

    [Fact]
    public async Task A_refused_approval_writes_no_comment()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        await Assert.ThrowsAsync<ForbiddenException>(() => ApproveAsync(host, id, Ravi, reason: "I approve my own request."));
        await Assert.ThrowsAsync<NotFoundException>(() => ApproveAsync(host, id, Priya, reason: "Let me in."));

        Assert.Empty(await host.Db.RequestComments.ToListAsync());
    }

    [Fact]
    public async Task A_rejection_is_saved_in_the_conversation_as_a_rejection()
    {
        var host = await CreateAsync();
        var id = await RaiseVpnAsync(host);

        await RejectAsync(host, id, reason: "Contractors use the guest network.");

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.Rejection, comment.Kind);
        Assert.Null(comment.HoldReason);
        Assert.Equal("Contractors use the guest network.", comment.Body);
    }

    [Fact]
    public async Task The_approvers_email_quotes_what_the_assignee_wrote_and_not_the_original_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        await HoldForApprovalAsync(host, id, "Needs a licence for the CAD tool.");

        var email = host.Outbox.Sent.Single(item => item.Event == "ApprovalRequested" && item.RecipientId == Asha);
        Assert.Contains("Why approval is needed", email.Message.HtmlBody);
        Assert.Contains("Needs a licence for the CAD tool.", email.Message.HtmlBody);
        Assert.DoesNotContain("black screen", email.Message.HtmlBody);
    }

    [Fact]
    public async Task Without_a_note_the_approvers_email_still_quotes_the_original_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        await HoldForApprovalAsync(host, id, null);

        var email = host.Outbox.Sent.Single(item => item.Event == "ApprovalRequested" && item.RecipientId == Asha);
        Assert.DoesNotContain("Why approval is needed", email.Message.HtmlBody);
        Assert.Contains("black screen", email.Message.HtmlBody);
    }

    [Fact]
    public async Task An_assignee_can_ask_an_admin_to_approve_a_hold_and_the_clock_stops()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        var held = await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, "Needs a licence.", null), default);

        Assert.Equal(HoldReason.Approval, held.HoldReason);
        Assert.Equal(SlaState.Paused, held.Sla.State);
        Assert.Equal(ApprovalKind.AssigneeHold, held.Approval!.Kind);
        Assert.Equal(ApproverType.Admin, held.Approval.ApproverType);
        Assert.Equal("Asha Admin", held.Approval.ApproverName);
        Assert.DoesNotContain(RequestAction.Resume, (await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default)).Actions);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "ApprovalRequested" && email.RecipientId == Asha);
        Assert.Contains("on hold", host.Outbox.Sent.Single(email => email.Event == "ApprovalRequested").Message.HtmlBody);
    }

    [Fact]
    public async Task Approving_an_assignees_hold_returns_the_request_to_in_progress_with_the_same_assignee()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, null, null), default);
        host.Outbox.Sent.Clear();

        var detail = await ApproveAsync(host, id, Asha, Roles.Admin);

        Assert.Equal(RequestStatus.InProgress, detail.Status);
        Assert.Equal("Sam Assignee", detail.AssigneeName);
        Assert.Equal(SlaState.OnTrack, detail.Sla.State);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "Approved" && email.RecipientId == Ravi);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "Approved" && email.RecipientId == Sam);
    }

    [Fact]
    public async Task Rejecting_an_assignees_hold_resolves_the_request_with_the_reason_and_blocks_reopen()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, null, null), default);
        host.Outbox.Sent.Clear();

        var detail = await RejectAsync(host, id, Asha, Roles.Admin, "No budget for a new licence.");

        Assert.Equal(RequestStatus.Resolved, detail.Status);
        Assert.Equal("No budget for a new licence.", detail.Approval!.DecisionReason);
        Assert.Contains(host.Outbox.Sent, email => email.Event == "Rejected" && email.RecipientId == Sam);
        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Please reconsider.", null), default));
    }

    [Fact]
    public async Task A_manager_cannot_decide_an_assignees_hold_on_a_request_that_is_not_theirs()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, null, null), default);

        await Assert.ThrowsAsync<NotFoundException>(() => ApproveAsync(host, id, Meera));
    }
}
