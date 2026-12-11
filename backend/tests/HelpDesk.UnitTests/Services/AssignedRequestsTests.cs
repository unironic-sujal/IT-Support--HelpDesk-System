using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AssignedRequestsTests
{
    private static RequestListQuery Urgent => new() { Sort = RequestSortField.Urgency, Descending = false };

    [Fact]
    public async Task The_list_holds_only_my_open_requests_by_default_and_resolved_ones_on_request()
    {
        var host = await CreateAsync();
        var mine = await host.RaiseHardwareAsync(Sam);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.RaiseHardwareAsync(Neha);
        await host.StartAsync(done);
        await host.ResolveAsync(done);

        var open = await host.Requests.GetAssignedAsync(Sam, new RequestListQuery(), default);
        var resolved = await host.Requests.GetAssignedAsync(Sam, new RequestListQuery { Status = RequestStatus.Resolved }, default);

        Assert.Equal(new[] { mine }, open.Items.Select(item => item.Id));
        Assert.Equal(new[] { done }, resolved.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Requests_are_ordered_by_priority_then_by_the_nearest_sla_due_time_with_paused_ones_last()
    {
        var host = await CreateAsync();
        var older = await host.RaiseHardwareAsync(Sam);
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        var newer = await host.RaiseHardwareAsync(Sam);
        var outage = await host.RaiseOutageAsync(Sam);
        var paused = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(paused);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, paused, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty, null, null), default);

        var list = await host.Requests.GetAssignedAsync(Sam, Urgent, default);

        Assert.Equal(new[] { outage, older, newer, paused }, list.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Each_row_carries_the_sla_state()
    {
        var host = await CreateAsync();
        var id = await host.RaiseOutageAsync(Sam);
        host.Clock.Advance(TimeSpan.FromHours(7));

        var row = (await host.Requests.GetAssignedAsync(Sam, Urgent, default)).Items.Single();

        Assert.Equal(id, row.Id);
        Assert.Equal(SlaState.AtRisk, row.Sla.State);
        Assert.Equal(60, row.Sla.RemainingMinutes);
        Assert.Equal("Ravi Requester", row.RequesterName);
    }

    [Fact]
    public async Task Search_finds_a_request_by_the_requesters_name()
    {
        var host = await CreateAsync();
        await host.RaiseHardwareAsync(Sam);

        var found = await host.Requests.GetAssignedAsync(Sam, new RequestListQuery { Search = "Ravi" }, default);
        var none = await host.Requests.GetAssignedAsync(Sam, new RequestListQuery { Search = "Priya" }, default);

        Assert.Single(found.Items);
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task The_summary_counts_open_at_risk_on_hold_and_recently_resolved_work()
    {
        var host = await CreateAsync();
        await host.RaiseOutageAsync(Sam);
        var held = await host.RaiseHardwareAsync(Sam);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.RaiseHardwareAsync(Neha);
        await host.StartAsync(held);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, held, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty, null, null), default);
        await host.StartAsync(done);
        await host.ResolveAsync(done);
        host.Clock.Advance(TimeSpan.FromHours(7));

        var summary = await host.Requests.GetAssignedSummaryAsync(Sam, default);

        Assert.Equal(2, summary.Open);
        Assert.Equal(1, summary.AtRisk);
        Assert.Equal(1, summary.OnHold);
        Assert.Equal(1, summary.ResolvedThisWeek);
    }

    [Fact]
    public async Task An_assignee_with_nothing_assigned_gets_an_empty_list_and_zero_counts()
    {
        var host = await CreateAsync();

        var list = await host.Requests.GetAssignedAsync(Neha, new RequestListQuery(), default);
        var summary = await host.Requests.GetAssignedSummaryAsync(Neha, default);

        Assert.Empty(list.Items);
        Assert.Equal(new AssignedSummaryDto(0, 0, 0, 0), summary);
    }
}
