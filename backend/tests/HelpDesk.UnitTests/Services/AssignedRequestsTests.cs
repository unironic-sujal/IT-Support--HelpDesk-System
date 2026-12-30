using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AssignedRequestsTests
{
    private static AssignedRequestsQuery Urgent => new() { Sort = RequestSortField.Urgency, Descending = false };

    [Fact]
    public async Task The_list_holds_only_my_open_requests_by_default_and_resolved_ones_on_request()
    {
        var host = await CreateAsync();
        var mine = await host.RaiseHardwareAsync(Sam);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.RaiseHardwareAsync(Neha);
        await host.StartAsync(done);
        await host.ResolveAsync(done);

        var open = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery(), default);
        var resolved = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { Status = RequestStatus.Resolved }, default);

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

        var found = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { Search = "Ravi" }, default);
        var none = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { Search = "Priya" }, default);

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
        Assert.Equal(3, summary.Total);
        Assert.Equal(1, summary.New);
        Assert.Equal(0, summary.InProgress);
        Assert.Equal(1, summary.Resolved);
    }

    [Fact]
    public async Task At_risk_and_overdue_are_separate_views_and_their_counts_match_the_lists()
    {
        var host = await CreateAsync();
        var overdue = await host.RaiseOutageAsync(Sam);
        host.Clock.Advance(TimeSpan.FromHours(2));
        var atRisk = await host.RaiseOutageAsync(Sam);
        await host.RaiseHardwareAsync(Sam);
        await host.RaiseOutageAsync(Neha);
        host.Clock.Advance(TimeSpan.FromHours(7));

        var overdueView = await ViewAsync(host, AssignedQuickView.Overdue);
        var atRiskView = await ViewAsync(host, AssignedQuickView.AtRisk);
        var summary = await host.Requests.GetAssignedSummaryAsync(Sam, default);

        Assert.Equal(new[] { overdue }, overdueView);
        Assert.Equal(new[] { atRisk }, atRiskView);
        Assert.Equal((1, 1), (summary.Overdue, summary.AtRisk));
    }

    [Fact]
    public async Task The_all_view_adds_the_resolved_requests_and_a_chosen_status_still_narrows_it()
    {
        var host = await CreateAsync();
        var open = await host.RaiseHardwareAsync(Sam);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(done);
        await host.ResolveAsync(done);

        var all = await ViewAsync(host, AssignedQuickView.All);
        var narrowed = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { View = AssignedQuickView.All, Status = RequestStatus.New }, default);

        Assert.Equal(new[] { open, done }, all.Order());
        Assert.Equal(new[] { open }, narrowed.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task A_request_counts_as_answered_only_after_the_requester_replies_to_the_question()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await ReplyAsync(host, id, Ravi, Roles.Requester, "Any news?");
        await HoldAsync(host, id, HoldReason.Information);
        Assert.Empty(await ViewAsync(host, AssignedQuickView.RequesterReplied));

        await ReplyAsync(host, id, Ravi, Roles.Requester, "It is a Dell WD19.");
        await ReplyAsync(host, id, Sam, Roles.Assignee, "Check the vendor page.", isInternal: true);

        Assert.Equal(new[] { id }, await ViewAsync(host, AssignedQuickView.RequesterReplied));
        Assert.True((await host.Requests.GetAssignedAsync(Sam, Urgent, default)).Items.Single().RequesterReplied);
        Assert.Equal(1, (await host.Requests.GetAssignedSummaryAsync(Sam, default)).RequesterReplied);
        Assert.Equal(RequestStatus.BlockedWaitingForApproval, (await host.Db.Requests.SingleAsync(item => item.Id == id)).Status);
    }

    [Fact]
    public async Task Both_sides_agree_on_whose_turn_it_is()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await HoldAsync(host, id, HoldReason.Information);
        await AssertTurnAsync(host, id, requesterMustReply: true);

        await ReplyAsync(host, id, Ravi, Roles.Requester, "It is a Dell WD19.");
        await AssertTurnAsync(host, id, requesterMustReply: false);

        await ReplyAsync(host, id, Sam, Roles.Assignee, "And the serial number?");
        await AssertTurnAsync(host, id, requesterMustReply: true);
    }

    [Fact]
    public async Task Another_question_from_support_or_resuming_the_work_clears_the_answer()
    {
        var host = await CreateAsync();
        var asked = await host.RaiseHardwareAsync(Sam);
        var resumed = await host.RaiseHardwareAsync(Sam);
        foreach (var id in new[] { asked, resumed })
        {
            await host.StartAsync(id);
            await HoldAsync(host, id, HoldReason.Information);
            await ReplyAsync(host, id, Ravi, Roles.Requester, "It is a Dell WD19.");
        }

        await ReplyAsync(host, asked, Sam, Roles.Assignee, "And the serial number?");
        await host.StartAsync(resumed);

        Assert.Empty(await ViewAsync(host, AssignedQuickView.RequesterReplied));
        Assert.All((await host.Requests.GetAssignedAsync(Sam, Urgent, default)).Items, item => Assert.False(item.RequesterReplied));
    }

    [Fact]
    public async Task A_message_on_a_request_held_for_a_third_party_is_not_an_answer()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await HoldAsync(host, id, HoldReason.ThirdParty);
        await ReplyAsync(host, id, Ravi, Roles.Requester, "Thank you.");

        Assert.Empty(await ViewAsync(host, AssignedQuickView.RequesterReplied));
    }

    [Fact]
    public async Task An_answered_request_leads_its_priority_but_never_passes_a_higher_one()
    {
        var host = await CreateAsync();
        var waiting = await host.RaiseHardwareAsync(Sam);
        var running = await host.RaiseHardwareAsync(Sam);
        var outage = await host.RaiseOutageAsync(Sam);
        var answered = await host.RaiseHardwareAsync(Sam);
        foreach (var id in new[] { waiting, answered })
        {
            await host.StartAsync(id);
            await HoldAsync(host, id, HoldReason.Information);
        }

        await ReplyAsync(host, answered, Ravi, Roles.Requester, "It is a Dell WD19.");

        var urgent = await host.Requests.GetAssignedAsync(Sam, Urgent, default);
        var reversed = await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { Sort = RequestSortField.Urgency, Descending = true }, default);

        Assert.Equal(new[] { outage, answered, running, waiting }, urgent.Items.Select(item => item.Id));
        Assert.Equal(new[] { waiting, running, answered, outage }, reversed.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task An_assignee_with_nothing_assigned_gets_an_empty_list_and_zero_counts()
    {
        var host = await CreateAsync();

        var list = await host.Requests.GetAssignedAsync(Neha, new AssignedRequestsQuery(), default);
        var summary = await host.Requests.GetAssignedSummaryAsync(Neha, default);

        Assert.Empty(list.Items);
        Assert.Equal(new AssignedSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, summary.IsAvailable, summary.SubCategories), summary);
    }

    [Fact]
    public async Task The_summary_tells_an_assignee_whether_they_are_available_and_which_active_sub_categories_they_handle()
    {
        var host = await CreateAsync();
        host.Db.AssigneeSubCategories.RemoveRange(host.Db.AssigneeSubCategories);
        var names = await host.Db.SubCategories.OrderBy(item => item.SortOrder).ThenBy(item => item.Id).Take(4).ToListAsync();
        foreach (var (assignee, subCategory) in new[] { (Sam, names[2]), (Sam, names[0]), (Sam, names[1]), (Neha, names[3]) })
        {
            host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = assignee, SubCategoryId = subCategory.Id, CreatedAt = host.Clock.GetUtcNow() });
        }

        names[1].IsActive = false;
        (await host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await host.Db.SaveChangesAsync();
        await host.RaiseHardwareAsync(Sam);

        var sam = await host.Requests.GetAssignedSummaryAsync(Sam, default);
        var neha = await host.Requests.GetAssignedSummaryAsync(Neha, default);

        Assert.True(sam.IsAvailable);
        Assert.Equal([names[0].Name, names[2].Name], sam.SubCategories);
        Assert.False(neha.IsAvailable);
        Assert.Equal([names[3].Name], neha.SubCategories);
    }

    private static async Task<IReadOnlyList<int>> ViewAsync(WorkflowTestHost host, AssignedQuickView view) =>
        (await host.Requests.GetAssignedAsync(Sam, new AssignedRequestsQuery { View = view }, default)).Items.Select(item => item.Id).ToList();

    /// <summary>The Requester's row, filter, count and page say the opposite of what the Assignee's queue says.</summary>
    private static async Task AssertTurnAsync(WorkflowTestHost host, int id, bool requesterMustReply)
    {
        var row = (await host.Requests.GetMineAsync(Ravi, new MyRequestsQuery(), default)).Items.Single();
        var filtered = await host.Requests.GetMineAsync(Ravi, new MyRequestsQuery { NeedsReply = true }, default);
        var summary = await host.Requests.GetMineSummaryAsync(Ravi, default);
        var detail = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);
        var answered = await ViewAsync(host, AssignedQuickView.RequesterReplied);

        Assert.Equal(requesterMustReply, row.NeedsReply);
        Assert.Equal(requesterMustReply ? 1 : 0, filtered.TotalCount);
        Assert.Equal(requesterMustReply ? 1 : 0, summary.NeedsReply);
        Assert.Equal(!requesterMustReply, detail.RequesterReplied);
        Assert.Equal(requesterMustReply ? 0 : 1, answered.Count);
    }

    private static Task HoldAsync(WorkflowTestHost host, int id, HoldReason reason) =>
        host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, reason, "Which dock model is it?", null), default);

    private static Task ReplyAsync(WorkflowTestHost host, int id, int author, string role, string text, bool isInternal = false)
    {
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        return host.Comments.AddAsync(author, role, id, new AddCommentDto(text, isInternal), default);
    }
}
