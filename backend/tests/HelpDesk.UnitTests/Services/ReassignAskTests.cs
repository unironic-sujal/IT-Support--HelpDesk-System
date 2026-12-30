using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ReassignAskTests
{
    private const string Reason = "This needs the network team. I only do laptops.";

    private static async Task<(WorkflowTestHost Host, int Id)> StartedAsync()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        return (host, id);
    }

    private static async Task<(WorkflowTestHost Host, int Id)> AskedAsync()
    {
        var (host, id) = await StartedAsync();
        await AskAsync(host, id);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        return (host, id);
    }

    private static Task<RequestDetailDto> AskAsync(WorkflowTestHost host, int id, int actor = Sam, string role = Roles.Assignee, string reason = Reason) =>
        host.ReassignAsks.AskAsync(actor, role, id, new ReassignAskDto(reason, null), default);

    private static Task<RequestDetailDto> DeclineAsync(WorkflowTestHost host, int id, int actor = Asha, string role = Roles.Admin) =>
        host.ReassignAsks.DeclineAsync(actor, role, id, new ReassignAskDto("Neha is away, please keep it.", null), default);

    private static Task<RequestDetailDto> WithdrawAsync(WorkflowTestHost host, int id, int actor = Sam, string role = Roles.Assignee) =>
        host.ReassignAsks.WithdrawAsync(actor, role, id, new WithdrawReassignAskDto(null), default);

    private static Task<RequestDetailDto> AssignAsync(WorkflowTestHost host, int id, int assignee = Neha) =>
        host.Workflow.AssignAsync(Asha, Roles.Admin, id, new AssignRequestDto(assignee, null), default);

    private static Task<ReassignAsk> OnlyAskAsync(WorkflowTestHost host) => host.Db.ReassignAsks.AsNoTracking().SingleAsync();

    [Fact]
    public async Task Asking_records_the_reason_and_changes_nothing_about_the_work()
    {
        var (host, id) = await StartedAsync();
        var before = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default);

        var detail = await AskAsync(host, id, reason: $"  {Reason} ");

        Assert.Equal(new PendingReassignAskDto("Sam Assignee", Reason, host.Clock.GetUtcNow()), detail.ReassignAsk);
        Assert.Equal((RequestStatus.InProgress, "Sam Assignee", before.Sla.DueAt), (detail.Status, detail.AssigneeName, detail.Sla.DueAt));
        Assert.Contains(RequestAction.WithdrawReassignAsk, detail.Actions);
        Assert.DoesNotContain(RequestAction.AskReassign, detail.Actions);
        var history = (await host.Requests.GetHistoryAsync(Sam, Roles.Assignee, id, default))[^1];
        Assert.Equal((HistoryEventType.ReassignAsked, Reason, "Sam Assignee"), (history.EventType, history.Reason, history.ActorName));
    }

    [Fact]
    public async Task Every_admin_gets_an_email_and_a_bell_line_with_the_reason_and_nobody_else_does()
    {
        var (host, id) = await StartedAsync();

        await AskAsync(host, id);

        var mail = Assert.Single(host.Outbox.Sent);
        Assert.Equal(("ReassignAsked", (int?)Asha), (mail.Event, mail.RecipientId));
        Assert.Contains("Sam Assignee asks to reassign this request", mail.Message.Subject);
        Assert.Contains("I only do laptops.", mail.Message.HtmlBody);
        var bell = await host.Db.Notifications.SingleAsync(item => item.Type == "ReassignAsked");
        Assert.Equal((Asha, (int?)id), (bell.UserId, bell.RequestId));
    }

    [Theory]
    [InlineData(Ravi, Roles.Requester)]
    [InlineData(Asha, Roles.Admin)]
    public async Task Only_its_assignee_can_ask(int actor, string role)
    {
        var (host, id) = await StartedAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => AskAsync(host, id, actor, role));

        Assert.Empty(host.Db.ReassignAsks);
        Assert.Empty(host.Outbox.Sent);
    }

    [Fact]
    public async Task For_another_assignee_and_another_requester_the_request_does_not_exist()
    {
        var (host, id) = await AskedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => AskAsync(host, id, Neha));
        await Assert.ThrowsAsync<NotFoundException>(() => WithdrawAsync(host, id, Neha));
        await Assert.ThrowsAsync<NotFoundException>(() => DeclineAsync(host, id, Priya, Roles.Requester));
    }

    [Fact]
    public async Task It_can_be_asked_once_at_a_time_and_not_on_a_resolved_request()
    {
        var (host, id) = await AskedAsync();
        await Assert.ThrowsAsync<ConflictException>(() => AskAsync(host, id));

        var done = await host.RaiseHardwareAsync();
        await host.StartAsync(done);
        await host.ResolveAsync(done);
        await Assert.ThrowsAsync<ConflictException>(() => AskAsync(host, done));

        Assert.Equal(1, await host.Db.ReassignAsks.CountAsync());
    }

    [Fact]
    public async Task The_requester_learns_nothing_about_it()
    {
        var (host, id) = await AskedAsync();
        await DeclineAsync(host, id);
        await AskAsync(host, id);
        await WithdrawAsync(host, id);
        await AskAsync(host, id);

        var detail = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);
        var history = await host.Requests.GetHistoryAsync(Ravi, Roles.Requester, id, default);
        var staff = await host.Requests.GetHistoryAsync(Asha, Roles.Admin, id, default);

        Assert.Null(detail.ReassignAsk);
        Assert.DoesNotContain(history, entry => entry.EventType is HistoryEventType.ReassignAsked or HistoryEventType.ReassignDeclined or HistoryEventType.ReassignWithdrawn);
        Assert.Equal(history.Count + 5, staff.Count);
        Assert.DoesNotContain(await host.Comments.ListAsync(Ravi, Roles.Requester, id, default), comment => comment.Body.Contains("laptops", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Db.Notifications, item => item.UserId == Ravi && item.Type.StartsWith("Reassign"));
    }

    [Fact]
    public async Task Reassigning_answers_the_ask_and_tells_the_one_who_asked_without_a_link_they_could_not_open()
    {
        var (host, id) = await AskedAsync();

        var detail = await AssignAsync(host, id);

        var ask = await OnlyAskAsync(host);
        Assert.Equal((ReassignAskOutcome.Reassigned, (int?)Asha, (DateTimeOffset?)host.Clock.GetUtcNow()), (ask.Outcome, ask.ClosedById, ask.ClosedAt));
        Assert.Null(detail.ReassignAsk);
        Assert.DoesNotContain(RequestAction.DeclineReassignAsk, detail.Actions);
        var bell = await host.Db.Notifications.SingleAsync(item => item.Type == "ReassignAccepted");
        Assert.Equal((Sam, (int?)null), (bell.UserId, bell.RequestId));
        Assert.Contains("Neha Assignee handles this request now", bell.Body);
        Assert.Equal([Neha, Ravi], host.Outbox.Sent.Select(mail => mail.RecipientId!.Value).Order().Reverse());
    }

    [Fact]
    public async Task A_reassignment_nobody_asked_for_sends_what_it_always_did()
    {
        var (host, id) = await StartedAsync();

        await AssignAsync(host, id);

        Assert.DoesNotContain(host.Db.Notifications, item => item.UserId == Sam && item.Type == "ReassignAccepted");
    }

    [Fact]
    public async Task The_new_assignee_can_ask_in_their_turn()
    {
        var (host, id) = await AskedAsync();
        await AssignAsync(host, id);

        var detail = await AskAsync(host, id, Neha);

        Assert.Equal("Neha Assignee", detail.ReassignAsk!.AskedByName);
    }

    [Fact]
    public async Task An_admin_can_leave_it_where_it_is_and_the_assignee_gets_the_answer()
    {
        var (host, id) = await AskedAsync();

        var detail = await DeclineAsync(host, id);

        Assert.Equal(ReassignAskOutcome.Declined, (await OnlyAskAsync(host)).Outcome);
        Assert.Equal(("Sam Assignee", (PendingReassignAskDto?)null), (detail.AssigneeName, detail.ReassignAsk));
        var mail = Assert.Single(host.Outbox.Sent);
        Assert.Equal(("ReassignDeclined", (int?)Sam), (mail.Event, mail.RecipientId));
        Assert.Contains("Neha is away, please keep it.", mail.Message.HtmlBody);
        var again = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default);
        Assert.Contains(RequestAction.AskReassign, again.Actions);
    }

    [Theory]
    [InlineData(Sam, Roles.Assignee)]
    [InlineData(Ravi, Roles.Requester)]
    public async Task Only_an_admin_can_decline(int actor, string role)
    {
        var (host, id) = await AskedAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => DeclineAsync(host, id, actor, role));

        Assert.Equal(ReassignAskOutcome.Pending, (await OnlyAskAsync(host)).Outcome);
    }

    [Fact]
    public async Task The_assignee_can_take_it_back_and_nobody_is_emailed()
    {
        var (host, id) = await AskedAsync();

        var detail = await WithdrawAsync(host, id);

        Assert.Null(detail.ReassignAsk);
        Assert.Contains(RequestAction.AskReassign, detail.Actions);
        Assert.Equal(ReassignAskOutcome.Withdrawn, (await OnlyAskAsync(host)).Outcome);
        Assert.Empty(host.Outbox.Sent);
        await Assert.ThrowsAsync<ForbiddenException>(() => WithdrawAsync(host, id, Asha, Roles.Admin));
    }

    [Fact]
    public async Task An_ask_that_was_already_answered_can_neither_be_declined_nor_taken_back()
    {
        var (host, id) = await AskedAsync();
        await WithdrawAsync(host, id);

        await Assert.ThrowsAsync<ConflictException>(() => WithdrawAsync(host, id));
        await Assert.ThrowsAsync<ConflictException>(() => DeclineAsync(host, id));
        Assert.Empty(host.Outbox.Sent);
    }

    [Fact]
    public async Task Resolving_the_request_ends_the_ask_and_reopening_does_not_bring_it_back()
    {
        var (host, id) = await AskedAsync();

        await host.ResolveAsync(id);

        Assert.Equal((ReassignAskOutcome.RequestClosed, (int?)Sam), ((await OnlyAskAsync(host)).Outcome, (await OnlyAskAsync(host)).ClosedById));
        Assert.Equal(0, (await host.Requests.GetAllSummaryAsync(default)).ReassignAsked);
        await host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Still broken.", null), default);
        Assert.Null((await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default)).ReassignAsk);
    }

    [Fact]
    public async Task A_rejected_approval_closes_the_request_and_with_it_the_ask()
    {
        var (host, id) = await AskedAsync();
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, "Needs a licence.", null), default);

        await host.Approvals.RejectAsync(Asha, Roles.Admin, id, new RejectRequestDto("No budget.", null), default);

        Assert.Equal(ReassignAskOutcome.RequestClosed, (await OnlyAskAsync(host)).Outcome);
    }

    [Fact]
    public async Task It_can_be_asked_while_the_request_is_on_hold_and_survives_the_status_changes()
    {
        var (host, id) = await StartedAsync();
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty, null, null), default);
        await AskAsync(host, id);

        var resumed = await host.StartAsync(id);

        Assert.NotNull(resumed.ReassignAsk);
    }

    [Fact]
    public async Task The_admin_finds_the_asks_in_their_own_view_with_a_count_and_a_mark()
    {
        var (host, id) = await AskedAsync();
        await host.RaiseHardwareAsync(Neha);

        var view = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.ReassignAsked }, default);
        var all = await host.Requests.GetAllAsync(new AllRequestsQuery(), default);

        Assert.Equal([id], view.Items.Select(item => item.Id));
        Assert.Equal([id], all.Items.Where(item => item.ReassignAsked).Select(item => item.Id));
        Assert.Equal(1, (await host.Requests.GetAllSummaryAsync(default)).ReassignAsked);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Wrong team.", true)]
    public void A_reason_is_needed(string reason, bool valid) =>
        Assert.Equal(valid, new ReassignAskDtoValidator().Validate(new ReassignAskDto(reason, null)).IsValid);

    [Fact]
    public void The_reason_and_the_version_are_checked()
    {
        var sut = new ReassignAskDtoValidator();

        Assert.True(sut.Validate(new ReassignAskDto(new string('a', 1000), "AAAAAAAAB9E=")).IsValid);
        Assert.False(sut.Validate(new ReassignAskDto(new string('a', 1001), null)).IsValid);
        Assert.False(sut.Validate(new ReassignAskDto("Wrong team.", "not base 64!")).IsValid);
        Assert.False(new WithdrawReassignAskDtoValidator().Validate(new WithdrawReassignAskDto("not base 64!")).IsValid);
    }
}
