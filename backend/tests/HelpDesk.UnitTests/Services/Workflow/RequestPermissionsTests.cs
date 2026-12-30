using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Workflow;
using Xunit;

namespace HelpDesk.UnitTests.Services.Workflow;

public class RequestPermissionsTests
{
    private const int Ravi = 1;
    private const int Priya = 2;
    private const int Sam = 3;
    private const int Neha = 4;
    private const int Asha = 5;

    private static RequestState State(
        RequestStatus status,
        HoldReason? hold = null,
        ResolutionType? resolution = null,
        int? assignee = Sam) => new(status, hold, resolution, Ravi, assignee, Priority.Medium);

    [Theory]
    [InlineData(Ravi, Roles.Requester, true)]
    [InlineData(Priya, Roles.Requester, false)]
    [InlineData(Sam, Roles.Assignee, true)]
    [InlineData(Neha, Roles.Assignee, false)]
    [InlineData(Asha, Roles.Admin, true)]
    public void Visibility_follows_the_permission_matrix(int userId, string role, bool visible)
    {
        Assert.Equal(visible, RequestPermissions.CanView(Ravi, Sam, userId, role));
    }

    [Fact]
    public void An_unassigned_request_is_visible_to_no_assignee()
    {
        Assert.False(RequestPermissions.CanView(Ravi, null, Sam, Roles.Assignee));
    }

    [Fact]
    public void An_assignee_on_a_new_request_can_start_prioritise_add_notes_and_ask_to_reassign()
    {
        var actions = RequestPermissions.ActionsFor(State(RequestStatus.New), Sam, Roles.Assignee);

        Assert.Equal(new[] { RequestAction.Start, RequestAction.ChangePriority, RequestAction.AddInternalNote, RequestAction.Comment, RequestAction.Attach, RequestAction.AskReassign }, actions);
    }

    [Fact]
    public void A_new_request_without_an_assignee_cannot_be_started_even_by_an_admin()
    {
        var actions = RequestPermissions.ActionsFor(State(RequestStatus.New, assignee: null), Asha, Roles.Admin);

        Assert.DoesNotContain(RequestAction.Start, actions);
    }

    [Fact]
    public void In_progress_offers_hold_resolve_and_priority()
    {
        var actions = RequestPermissions.ActionsFor(State(RequestStatus.InProgress), Sam, Roles.Assignee);

        Assert.Equal(
            new[] { RequestAction.Hold, RequestAction.Resolve, RequestAction.ChangePriority, RequestAction.AddInternalNote, RequestAction.Comment, RequestAction.Attach, RequestAction.AskReassign },
            actions);
    }

    [Fact]
    public void An_information_hold_can_be_resumed_but_an_approval_hold_cannot()
    {
        var information = RequestPermissions.ActionsFor(State(RequestStatus.BlockedWaitingForApproval, HoldReason.Information), Sam, Roles.Assignee);
        var approval = RequestPermissions.ActionsFor(State(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval), Sam, Roles.Assignee);

        Assert.Contains(RequestAction.Resume, information);
        Assert.DoesNotContain(RequestAction.Resume, approval);
    }

    [Fact]
    public void A_pending_ask_is_the_assignees_to_take_back_and_the_admins_to_decide()
    {
        var asked = State(RequestStatus.InProgress) with { ReassignAsked = true };
        RequestAction[] about = [RequestAction.AskReassign, RequestAction.WithdrawReassignAsk, RequestAction.DeclineReassignAsk, RequestAction.Assign];

        Assert.Equal([RequestAction.WithdrawReassignAsk], RequestPermissions.ActionsFor(asked, Sam, Roles.Assignee).Intersect(about));
        Assert.Equal([RequestAction.Assign, RequestAction.DeclineReassignAsk], RequestPermissions.ActionsFor(asked, Asha, Roles.Admin).Intersect(about));
        Assert.Empty(RequestPermissions.ActionsFor(asked, Ravi, Roles.Requester).Intersect(about));
        Assert.Equal([RequestAction.Assign], RequestPermissions.ActionsFor(State(RequestStatus.InProgress), Asha, Roles.Admin).Intersect(about));
    }

    [Fact]
    public void An_assignee_who_is_only_the_approver_of_a_request_cannot_ask_for_it_to_be_reassigned()
    {
        var waiting = State(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval) with { IsApprover = true, CanDecide = true };

        Assert.DoesNotContain(RequestAction.AskReassign, RequestPermissions.ActionsFor(waiting, Neha, Roles.Assignee));
    }

    [Fact]
    public void The_requester_can_reopen_rate_and_comment_on_their_resolved_request_and_do_nothing_else()
    {
        var actions = RequestPermissions.ActionsFor(State(RequestStatus.Resolved, resolution: ResolutionType.Completed), Ravi, Roles.Requester);

        Assert.Equal(new[] { RequestAction.Reopen, RequestAction.Rate, RequestAction.Comment }, actions);
    }

    [Fact]
    public void A_request_closed_by_a_rejection_cannot_be_reopened_by_anyone()
    {
        var state = State(RequestStatus.Resolved, resolution: ResolutionType.RejectedByApprover);

        Assert.DoesNotContain(RequestAction.Reopen, RequestPermissions.ActionsFor(state, Ravi, Roles.Requester));
        Assert.DoesNotContain(RequestAction.Reopen, RequestPermissions.ActionsFor(state, Asha, Roles.Admin));
    }

    [Fact]
    public void An_assignee_cannot_reopen_and_a_resolved_request_cannot_change_priority()
    {
        var actions = RequestPermissions.ActionsFor(State(RequestStatus.Resolved, resolution: ResolutionType.Completed), Sam, Roles.Assignee);

        Assert.Equal(new[] { RequestAction.AddInternalNote, RequestAction.Comment }, actions);
    }

    [Fact]
    public void A_requester_never_gets_workflow_actions_on_an_open_request()
    {
        Assert.Equal(new[] { RequestAction.Comment, RequestAction.Attach }, RequestPermissions.ActionsFor(State(RequestStatus.InProgress), Ravi, Roles.Requester));
    }

    [Fact]
    public void An_approver_who_is_not_the_requester_can_read_and_decide_but_not_reopen_or_reply()
    {
        var waiting = State(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, assignee: null) with { IsApprover = true, CanDecide = true };
        var done = State(RequestStatus.Resolved, resolution: ResolutionType.Completed, assignee: null) with { IsApprover = true };

        Assert.Equal(new[] { RequestAction.Approve, RequestAction.Reject }, RequestPermissions.ActionsFor(waiting, Priya, Roles.Requester));
        Assert.Empty(RequestPermissions.ActionsFor(done, Priya, Roles.Requester));
    }

    [Fact]
    public void An_approver_can_see_the_request_whatever_their_role()
    {
        Assert.True(RequestPermissions.CanView(Ravi, null, Priya, Roles.Requester, isApprover: true));
        Assert.False(RequestPermissions.CanView(Ravi, null, Priya, Roles.Requester));
    }

    [Fact]
    public void Nobody_gets_actions_outside_their_visibility()
    {
        Assert.Empty(RequestPermissions.ActionsFor(State(RequestStatus.InProgress), Neha, Roles.Assignee));
        Assert.Empty(RequestPermissions.ActionsFor(State(RequestStatus.Resolved, resolution: ResolutionType.Completed), Priya, Roles.Requester));
    }

    [Theory]
    [InlineData(RequestStatus.New, Ravi, Roles.Requester, true)]
    [InlineData(RequestStatus.InProgress, Ravi, Roles.Requester, true)]
    [InlineData(RequestStatus.BlockedWaitingForApproval, Ravi, Roles.Requester, true)]
    [InlineData(RequestStatus.Resolved, Ravi, Roles.Requester, false)]
    [InlineData(RequestStatus.InProgress, Sam, Roles.Assignee, true)]
    [InlineData(RequestStatus.Resolved, Sam, Roles.Assignee, false)]
    [InlineData(RequestStatus.InProgress, Asha, Roles.Admin, true)]
    [InlineData(RequestStatus.Resolved, Asha, Roles.Admin, false)]
    [InlineData(RequestStatus.InProgress, Neha, Roles.Assignee, false)]
    [InlineData(RequestStatus.InProgress, Priya, Roles.Requester, false)]
    public void Files_can_be_added_by_the_requester_the_assignee_and_an_admin_while_the_request_is_open(RequestStatus status, int userId, string role, bool allowed)
    {
        Assert.Equal(allowed, RequestPermissions.CanAttach(status, Ravi, Sam, userId, role));
    }

    [Theory]
    [InlineData(RequestStatus.InProgress, Ravi, Ravi, Roles.Requester, true)]
    [InlineData(RequestStatus.Resolved, Ravi, Ravi, Roles.Requester, false)]
    [InlineData(RequestStatus.InProgress, Sam, Sam, Roles.Assignee, true)]
    [InlineData(RequestStatus.Resolved, Sam, Sam, Roles.Assignee, false)]
    [InlineData(RequestStatus.InProgress, Ravi, Sam, Roles.Assignee, false)]
    [InlineData(RequestStatus.InProgress, Sam, Ravi, Roles.Requester, false)]
    [InlineData(RequestStatus.InProgress, Ravi, Asha, Roles.Admin, true)]
    [InlineData(RequestStatus.Resolved, Ravi, Asha, Roles.Admin, true)]
    [InlineData(RequestStatus.Resolved, Asha, Asha, Roles.Admin, true)]
    public void A_file_can_be_removed_by_who_added_it_until_the_request_is_resolved_and_by_an_admin_at_any_time(RequestStatus status, int uploadedById, int userId, string role, bool allowed)
    {
        Assert.Equal(allowed, RequestPermissions.CanRemoveAttachment(status, uploadedById, userId, role));
    }

    [Fact]
    public void An_approver_reading_someone_elses_request_cannot_add_files()
    {
        var state = State(RequestStatus.BlockedWaitingForApproval) with { IsApprover = true, CanDecide = true };

        Assert.DoesNotContain(RequestAction.Attach, RequestPermissions.ActionsFor(state, WorkflowTestHost.Meera, Roles.Requester));
    }
}
