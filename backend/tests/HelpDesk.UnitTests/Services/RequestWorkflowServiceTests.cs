using FluentValidation;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class RequestWorkflowServiceTests
{
    private static ChangeStatusDto To(RequestStatus status, HoldReason? hold = null, string? comment = null) =>
        new(status, hold, comment, null);

    [Fact]
    public async Task New_request_starts_the_sla_clock_at_creation()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var request = await host.Db.Requests.SingleAsync(item => item.Id == id);

        Assert.Equal(host.Clock.GetUtcNow(), request.SlaRunStartedAt);
        Assert.Equal(host.Clock.GetUtcNow().AddMinutes(1440), request.SlaDueAt);
    }

    [Fact]
    public async Task The_assignee_moves_a_request_through_the_whole_flow_and_every_step_is_recorded()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var started = await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromHours(1));
        var blocked = await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which laptop is it?"), default);
        host.Clock.Advance(TimeSpan.FromHours(5));
        var resumed = await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.InProgress), default);
        host.Clock.Advance(TimeSpan.FromHours(1));
        var resolved = await host.ResolveAsync(id);

        Assert.Equal(RequestStatus.InProgress, started.Status);
        Assert.Equal(RequestStatus.BlockedWaitingForApproval, blocked.Status);
        Assert.Equal(HoldReason.Information, blocked.HoldReason);
        Assert.Equal(RequestStatus.InProgress, resumed.Status);
        Assert.Null(resumed.HoldReason);
        Assert.Equal(RequestStatus.Resolved, resolved.Status);
        Assert.NotNull(resolved.ResolvedAt);

        var history = await host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.StatusChanged).OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(
            new[] { "New>InProgress", "InProgress>BlockedWaitingForApproval", "BlockedWaitingForApproval>InProgress", "InProgress>Resolved" },
            history.Select(item => $"{item.OldValue}>{item.NewValue}"));
        Assert.Equal("Information", history[1].Reason);
        Assert.All(history, item => Assert.Equal(Sam, item.ActorUserId));
    }

    [Fact]
    public async Task The_sla_clock_pauses_while_blocked_and_stops_on_resolve()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromHours(2));
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty), default);

        var blocked = await host.Db.Requests.AsNoTracking().SingleAsync();
        Assert.Equal(2 * 3600, blocked.SlaConsumedSeconds);
        Assert.Null(blocked.SlaRunStartedAt);

        host.Clock.Advance(TimeSpan.FromDays(3));
        var detail = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default);
        Assert.Equal(SlaState.Paused, detail.Sla.State);
        Assert.Equal(120, detail.Sla.UsedMinutes);

        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.InProgress), default);
        host.Clock.Advance(TimeSpan.FromHours(1));
        var resolved = await host.ResolveAsync(id);

        Assert.Equal(SlaState.Met, resolved.Sla.State);
        Assert.Equal(180, resolved.Sla.UsedMinutes);
    }

    [Theory]
    [InlineData(HoldReason.Information)]
    [InlineData(HoldReason.ThirdParty)]
    [InlineData(HoldReason.Approval)]
    public async Task The_message_that_goes_with_a_hold_is_marked_as_a_hold_and_says_why(HoldReason reason)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.BlockedWaitingForApproval, reason, "Waiting on the vendor."), default);

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.OnHold, comment.Kind);
        Assert.Equal(reason, comment.HoldReason);
        Assert.Equal("Waiting on the vendor.", comment.Body);
        Assert.False(comment.IsInternal);
    }

    [Fact]
    public async Task The_resolution_comment_is_marked_as_a_resolution_and_has_no_hold_reason()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await host.ResolveAsync(id);

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.Resolution, comment.Kind);
        Assert.Null(comment.HoldReason);
    }

    [Fact]
    public async Task Words_that_go_with_resuming_work_are_a_plain_reply_and_the_hold_reason_does_not_follow_them()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty), default);

        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.InProgress, comment: "The vendor came back."), default);

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal(CommentKind.Reply, comment.Kind);
        Assert.Null(comment.HoldReason);
    }

    [Theory]
    [InlineData(Ravi, Roles.Requester, "Ravi Requester")]
    [InlineData(Asha, Roles.Admin, "Asha Admin")]
    public async Task Reopening_puts_the_reason_in_the_conversation_as_a_reopening(int actor, string role, string name)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        await host.Workflow.ReopenAsync(actor, role, id, new ReopenRequestDto("  It still will not boot.  ", null), default);

        var list = await host.Comments.ListAsync(Sam, Roles.Assignee, id, default);
        Assert.Equal(new[] { CommentKind.Resolution, CommentKind.Reopening }, list.Select(item => item.Kind));
        Assert.Equal("It still will not boot.", list[1].Body);
        Assert.Equal(name, list[1].AuthorName);
        Assert.False(list[1].IsInternal);
        Assert.Null(list[1].HoldReason);
    }

    [Fact]
    public async Task A_refused_reopen_writes_no_comment()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("It is not even resolved.", null), default));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            host.Workflow.ReopenAsync(Sam, Roles.Assignee, id, new ReopenRequestDto("Not mine to reopen.", null), default));

        Assert.Empty(await host.Db.RequestComments.ToListAsync());
    }

    [Fact]
    public async Task Resolving_saves_the_resolution_comment_in_the_conversation()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await host.ResolveAsync(id);

        var comment = await host.Db.RequestComments.SingleAsync();
        Assert.Equal("Replaced the battery.", comment.Body);
        Assert.Equal(Sam, comment.AuthorId);
        Assert.False(comment.IsInternal);
    }

    [Theory]
    [InlineData(RequestStatus.Resolved)]
    [InlineData(RequestStatus.BlockedWaitingForApproval)]
    [InlineData(RequestStatus.New)]
    public async Task A_change_not_in_the_table_is_refused_with_409_and_writes_nothing(RequestStatus target)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var historyBefore = await host.Db.RequestHistories.CountAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(target, target == RequestStatus.BlockedWaitingForApproval ? HoldReason.ThirdParty : null, "x"), default));

        Assert.Contains("New", error.Message);
        Assert.Equal(RequestStatus.New, (await host.Db.Requests.SingleAsync()).Status);
        Assert.Equal(historyBefore, await host.Db.RequestHistories.CountAsync());
        Assert.Empty(host.Db.RequestComments);
    }

    [Fact]
    public async Task New_straight_to_resolved_is_refused_for_an_admin_too_and_names_both_statuses()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() => host.ResolveAsync(id, Asha, Roles.Admin));

        Assert.Equal("A request that is New cannot be changed to Resolved.", error.Message);
    }

    [Fact]
    public async Task A_request_that_is_not_in_progress_cannot_go_blocked_and_a_resolved_one_cannot_be_blocked()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, To(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty), default));
    }

    [Fact]
    public async Task Starting_a_request_with_nobody_assigned_is_refused()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(assigneeId: null);

        var error = await Assert.ThrowsAsync<ConflictException>(() => host.StartAsync(id, Asha, Roles.Admin));

        Assert.Contains("Assign", error.Message);
    }

    [Fact]
    public async Task A_second_change_that_is_no_longer_valid_is_refused()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        // Two people press Start at the same moment: the second one meets a request that is already In Progress.
        await Assert.ThrowsAsync<ConflictException>(() => host.StartAsync(id, Asha, Roles.Admin));
    }

    [Fact]
    public async Task An_admin_can_change_the_status_of_any_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Neha);

        var started = await host.StartAsync(id, Asha, Roles.Admin);

        Assert.Equal(RequestStatus.InProgress, started.Status);
    }

    [Fact]
    public async Task A_requester_cannot_change_a_status_but_gets_404_on_someone_elses_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => host.StartAsync(id, Ravi, Roles.Requester));
        await Assert.ThrowsAsync<NotFoundException>(() => host.StartAsync(id, Priya, Roles.Requester));
    }

    [Fact]
    public async Task An_assignee_gets_404_on_a_request_assigned_to_someone_else()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Neha);

        await Assert.ThrowsAsync<NotFoundException>(() => host.StartAsync(id));
    }

    [Fact]
    public async Task The_requester_reopens_their_resolved_request_and_the_sla_resumes()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromHours(1));
        await host.ResolveAsync(id);
        host.Clock.Advance(TimeSpan.FromDays(1));

        var reopened = await host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("It broke again.", null), default);

        Assert.Equal(RequestStatus.InProgress, reopened.Status);
        Assert.Null(reopened.ResolvedAt);
        Assert.Equal(1, reopened.ReopenCount);
        Assert.Equal(host.Clock.GetUtcNow().AddMinutes(1440 - 60), (await host.Db.Requests.SingleAsync()).SlaDueAt);

        var history = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.Reopened);
        Assert.Equal("It broke again.", history.Reason);
        Assert.Equal(Ravi, history.ActorUserId);
    }

    [Fact]
    public async Task Reopen_is_refused_unless_the_request_is_resolved()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Please.", null), default));
    }

    [Fact]
    public async Task Reopen_is_for_the_requester_and_the_admin_only_and_not_for_another_requester()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);
        var dto = new ReopenRequestDto("It broke again.", null);

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Workflow.ReopenAsync(Sam, Roles.Assignee, id, dto, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Workflow.ReopenAsync(Priya, Roles.Requester, id, dto, default));
        var byAdmin = await host.Workflow.ReopenAsync(Asha, Roles.Admin, id, dto, default);
        Assert.Equal(RequestStatus.InProgress, byAdmin.Status);
    }

    [Fact]
    public async Task A_request_closed_by_a_rejection_cannot_be_reopened()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var request = await host.Db.Requests.SingleAsync();
        request.Status = RequestStatus.Resolved;
        request.ResolutionType = ResolutionType.RejectedByApprover;
        request.ResolvedAt = host.Clock.GetUtcNow();
        await host.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ReopenAsync(Asha, Roles.Admin, id, new ReopenRequestDto("Please.", null), default));

        Assert.Contains("Raise a new request", error.Message);
    }

    [Fact]
    public async Task An_assignee_changes_priority_with_a_reason_and_the_sla_target_follows()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromHours(2));

        var changed = await host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.Critical, "Blocks the whole team.", null), default);

        Assert.Equal(Priority.Critical, changed.Priority);
        Assert.Equal(240, changed.SlaTargetMinutes);
        Assert.Equal(host.Clock.GetUtcNow().AddMinutes(240 - 120), (await host.Db.Requests.SingleAsync()).SlaDueAt);

        var history = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.PriorityChanged);
        Assert.Equal(("Medium", "Critical", "Blocks the whole team.", (int?)Sam), (history.OldValue, history.NewValue, history.Reason, history.ActorUserId));
    }

    [Fact]
    public async Task Priority_cannot_be_changed_by_a_requester_or_on_another_assignees_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Neha);
        var dto = new ChangePriorityDto(Priority.High, "Urgent.", null);

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Workflow.ChangePriorityAsync(Ravi, Roles.Requester, id, dto, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, dto, default));
    }

    [Fact]
    public async Task The_outage_sub_category_cannot_go_below_High_but_can_go_to_Critical()
    {
        var host = await CreateAsync();
        var id = await host.RaiseOutageAsync();

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.Medium, "Seems minor.", null), default));
        var critical = await host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.Critical, "Whole site is down.", null), default);

        Assert.Contains("cannot be set below High", error.Errors.Single().ErrorMessage);
        Assert.Equal(Priority.Critical, critical.Priority);
    }

    [Fact]
    public async Task Priority_must_actually_change_and_a_resolved_request_keeps_its_priority()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await Assert.ThrowsAsync<ValidationException>(() =>
            host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.Medium, "Same.", null), default));

        await host.StartAsync(id);
        await host.ResolveAsync(id);
        await Assert.ThrowsAsync<ConflictException>(() =>
            host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.High, "Too late.", null), default));
    }

    [Fact]
    public async Task The_detail_lists_only_the_actions_the_viewer_may_take()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        var asAssignee = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default);
        var asRequester = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);

        Assert.Contains(RequestAction.Resolve, asAssignee.Actions);
        Assert.Equal(new[] { RequestAction.Comment, RequestAction.Attach }, asRequester.Actions);
    }

    [Fact]
    public async Task The_priority_options_leave_out_the_current_priority_and_anything_below_the_minimum()
    {
        var host = await CreateAsync();
        var hardware = await host.RaiseHardwareAsync();
        var outage = await host.RaiseOutageAsync();

        var forHardware = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, hardware, default);
        var forOutage = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, outage, default);
        var forRequester = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, hardware, default);

        Assert.Equal(new[] { Priority.Critical, Priority.High, Priority.Low }, forHardware.PriorityOptions.Select(option => option.Priority));
        Assert.Equal(new[] { 240, 480, 4320 }, forHardware.PriorityOptions.Select(option => option.SlaTargetMinutes));
        Assert.Equal(new[] { Priority.Critical }, forOutage.PriorityOptions.Select(option => option.Priority));
        Assert.Empty(forRequester.PriorityOptions);
    }
}
