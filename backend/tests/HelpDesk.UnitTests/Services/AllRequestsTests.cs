using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AllRequestsTests
{
    [Fact]
    public async Task The_admin_sees_every_request_with_requester_and_assignee_including_unassigned_ones()
    {
        var host = await CreateAsync();
        var assigned = await host.RaiseHardwareAsync(Sam);
        var unassigned = await host.RaiseHardwareAsync(assigneeId: null);

        var list = await host.Requests.GetAllAsync(new AllRequestsQuery(), default);

        Assert.Equal(2, list.TotalCount);
        var row = list.Items.Single(item => item.Id == assigned);
        Assert.Equal("Ravi Requester", row.RequesterName);
        Assert.Equal("Sam Assignee", row.AssigneeName);
        Assert.Equal(Sam, row.AssigneeId);
        Assert.Null(list.Items.Single(item => item.Id == unassigned).AssigneeName);
    }

    [Fact]
    public async Task Resolved_requests_stay_in_the_all_list_but_not_in_the_unassigned_view()
    {
        var host = await CreateAsync();
        var done = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(done);
        await host.ResolveAsync(done);
        var open = await host.RaiseHardwareAsync(assigneeId: null);

        var all = await host.Requests.GetAllAsync(new AllRequestsQuery(), default);
        var unassigned = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.Unassigned }, default);

        Assert.Equal(2, all.TotalCount);
        Assert.Equal(new[] { open }, unassigned.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task The_waiting_for_approval_view_holds_only_requests_blocked_for_approval()
    {
        var host = await CreateAsync();
        var waiting = await host.RaiseHardwareAsync(Sam);
        var infoHold = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(infoHold);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, infoHold, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which model?", null), default);
        var request = await host.Db.Requests.SingleAsync(item => item.Id == waiting);
        request.Status = RequestStatus.BlockedWaitingForApproval;
        request.HoldReason = HoldReason.Approval;
        await host.Db.SaveChangesAsync();

        var view = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.WaitingForApproval }, default);

        Assert.Equal(new[] { waiting }, view.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task The_overdue_view_holds_open_requests_past_their_target_and_marks_the_row()
    {
        var host = await CreateAsync();
        var late = await host.RaiseOutageAsync(Sam);
        host.Clock.Advance(TimeSpan.FromHours(9));
        var fresh = await host.RaiseHardwareAsync(Sam);

        var view = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.Overdue }, default);
        var all = await host.Requests.GetAllAsync(new AllRequestsQuery(), default);

        Assert.Equal(new[] { late }, view.Items.Select(item => item.Id));
        Assert.True(all.Items.Single(item => item.Id == late).IsOverdue);
        Assert.False(all.Items.Single(item => item.Id == fresh).IsOverdue);
    }

    [Fact]
    public async Task A_paused_or_resolved_request_is_never_overdue()
    {
        var host = await CreateAsync();
        var held = await host.RaiseOutageAsync(Sam);
        await host.StartAsync(held);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, held, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty, null, null), default);
        var done = await host.RaiseOutageAsync(Sam);
        await host.StartAsync(done);
        await host.ResolveAsync(done);
        host.Clock.Advance(TimeSpan.FromDays(3));

        var view = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.Overdue }, default);

        Assert.Empty(view.Items);
    }

    [Fact]
    public async Task The_assignee_filter_combines_with_the_shared_filters_and_search_finds_the_requester()
    {
        var host = await CreateAsync();
        var sam = await host.RaiseHardwareAsync(Sam);
        await host.RaiseOutageAsync(Sam);
        await host.RaiseHardwareAsync(Neha);

        var onlySam = await host.Requests.GetAllAsync(new AllRequestsQuery { AssigneeId = Sam, Priority = Priority.Medium }, default);
        var byRequester = await host.Requests.GetAllAsync(new AllRequestsQuery { Search = "Ravi Req" }, default);
        var nobody = await host.Requests.GetAllAsync(new AllRequestsQuery { Search = "Priya" }, default);

        Assert.Equal(new[] { sam }, onlySam.Items.Select(item => item.Id));
        Assert.Equal(3, byRequester.TotalCount);
        Assert.Equal(0, nobody.TotalCount);
    }

    [Fact]
    public async Task The_summary_counts_each_quick_view_regardless_of_other_filters()
    {
        var host = await CreateAsync();
        await host.RaiseOutageAsync(Sam);
        host.Clock.Advance(TimeSpan.FromHours(9));
        await host.RaiseHardwareAsync(assigneeId: null);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(done);
        await host.ResolveAsync(done);

        var summary = await host.Requests.GetAllSummaryAsync(default);

        Assert.Equal(new AllRequestsSummaryDto(3, 2, 1, 0, 0, 0, 1, 0, 1, 0), summary);
    }

    [Fact]
    public async Task An_empty_system_has_zero_counts()
    {
        var host = await CreateAsync();

        Assert.Equal(new AllRequestsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0), await host.Requests.GetAllSummaryAsync(default));
        Assert.Empty((await host.Requests.GetAllAsync(new AllRequestsQuery(), default)).Items);
    }

    [Fact]
    public void The_query_checks_the_view_the_assignee_and_the_shared_rules()
    {
        var sut = new AllRequestsQueryValidator();

        Assert.True(sut.Validate(new AllRequestsQuery { View = AdminQuickView.Overdue, AssigneeId = 3 }).IsValid);
        Assert.False(sut.Validate(new AllRequestsQuery { View = (AdminQuickView)9 }).IsValid);
        Assert.False(sut.Validate(new AllRequestsQuery { AssigneeId = 0 }).IsValid);
        Assert.False(sut.Validate(new AllRequestsQuery { PageSize = 7 }).IsValid);
    }
}
