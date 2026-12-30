using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class SlaWarningTests
{
    // An outage is High: 8 hours, at risk after 6h 24m.
    private static readonly TimeSpan AtRisk = TimeSpan.FromMinutes(384);
    private static readonly TimeSpan Target = TimeSpan.FromHours(8);

    private static async Task<(WorkflowTestHost Host, int Id)> OutageAsync(int? assigneeId = Sam)
    {
        var host = await CreateAsync();
        var id = await host.RaiseOutageAsync(assigneeId);
        host.Outbox.Sent.Clear();
        return (host, id);
    }

    /// <summary>The warnings sent so far, as "event to user".</summary>
    private static IEnumerable<string> Warnings(WorkflowTestHost host) =>
        host.Outbox.Sent.Where(mail => mail.Event.StartsWith("Sla", StringComparison.Ordinal)).Select(mail => $"{mail.Event} {mail.RecipientId}");

    private static Task SetStatusAsync(WorkflowTestHost host, int id, RequestStatus status, HoldReason? reason = null) =>
        host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(status, reason, "Waiting for the vendor.", null), default);

    [Fact]
    public async Task Nothing_is_sent_while_the_request_is_on_track()
    {
        var (host, _) = await OutageAsync();
        host.Clock.Advance(AtRisk - TimeSpan.FromMinutes(1));

        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));
        Assert.Empty(Warnings(host));
    }

    [Fact]
    public async Task The_assignee_gets_one_email_and_one_bell_line_when_a_request_becomes_at_risk()
    {
        var (host, id) = await OutageAsync();
        host.Clock.Advance(AtRisk);

        Assert.Equal(1, await host.SlaWarnings.SendDueAsync(default));

        var mail = Assert.Single(host.Outbox.Sent);
        Assert.Equal("SlaAtRisk", mail.Event);
        Assert.Equal($"{Sam}@helpdesk.local", mail.Message.To.ToString());
        Assert.Contains("At risk: 1h 36m left", mail.Message.Subject);
        Assert.Contains("1h 36m left of its 8h target", mail.Message.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{id}", mail.Message.HtmlBody);
        var bell = await host.Db.Notifications.SingleAsync(item => item.Type == "SlaAtRisk");
        Assert.Equal((Sam, "A request is close to its deadline", (int?)id), (bell.UserId, bell.Title, bell.RequestId));
    }

    [Fact]
    public async Task Each_warning_is_sent_once_however_often_the_check_runs()
    {
        var (host, _) = await OutageAsync();
        host.Clock.Advance(AtRisk);
        await host.SlaWarnings.SendDueAsync(default);
        await host.SlaWarnings.SendDueAsync(default);

        host.Clock.Advance(Target - AtRisk + TimeSpan.FromMinutes(12));
        Assert.Equal(1, await host.SlaWarnings.SendDueAsync(default));
        host.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));

        Assert.Equal([$"SlaAtRisk {Sam}", $"SlaOverdue {Sam}"], Warnings(host));
        Assert.Contains("passed its 8h target 12m ago", host.Outbox.Sent[^1].Message.HtmlBody);
    }

    [Fact]
    public async Task A_request_already_overdue_at_the_first_check_gets_only_the_overdue_warning()
    {
        var (host, _) = await OutageAsync();
        host.Clock.Advance(TimeSpan.FromHours(30));

        await host.SlaWarnings.SendDueAsync(default);

        Assert.Equal([$"SlaOverdue {Sam}"], Warnings(host));
        Assert.Contains("Overdue by", host.Outbox.Sent[^1].Message.HtmlBody);
        Assert.Contains("22h", host.Outbox.Sent[^1].Message.HtmlBody);
    }

    [Fact]
    public async Task A_request_on_hold_is_not_warned_about_and_resuming_does_not_repeat_a_warning()
    {
        var (host, id) = await OutageAsync();
        await SetStatusAsync(host, id, RequestStatus.InProgress);
        host.Clock.Advance(TimeSpan.FromHours(6));
        await SetStatusAsync(host, id, RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty);
        host.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));

        await SetStatusAsync(host, id, RequestStatus.InProgress);
        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));
        host.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, await host.SlaWarnings.SendDueAsync(default));

        await SetStatusAsync(host, id, RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty);
        await SetStatusAsync(host, id, RequestStatus.InProgress);
        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));
        Assert.Equal([$"SlaAtRisk {Sam}"], Warnings(host));
    }

    [Fact]
    public async Task A_resolved_request_and_one_without_an_assignee_are_left_alone()
    {
        var (host, id) = await OutageAsync();
        var unassigned = await host.RaiseOutageAsync(null);
        await host.StartAsync(id);
        await host.ResolveAsync(id);
        host.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(0, await host.SlaWarnings.SendDueAsync(default));

        // Once somebody has it, they are told that it is already late.
        (await host.Db.Requests.SingleAsync(item => item.Id == unassigned)).AssigneeId = Neha;
        await host.Db.SaveChangesAsync();
        Assert.Equal(1, await host.SlaWarnings.SendDueAsync(default));
        Assert.Equal([$"SlaOverdue {Neha}"], Warnings(host));
    }

    [Fact]
    public async Task A_request_handed_over_warns_its_new_assignee_too()
    {
        var (host, id) = await OutageAsync();
        host.Clock.Advance(AtRisk);
        await host.SlaWarnings.SendDueAsync(default);

        (await host.Db.Requests.SingleAsync(item => item.Id == id)).AssigneeId = Neha;
        await host.Db.SaveChangesAsync();
        await host.SlaWarnings.SendDueAsync(default);

        Assert.Equal([$"SlaAtRisk {Sam}", $"SlaAtRisk {Neha}"], Warnings(host));
    }

    [Fact]
    public async Task A_new_deadline_after_a_priority_change_can_be_warned_about_again()
    {
        var (host, id) = await OutageAsync();
        host.Clock.Advance(AtRisk);
        await host.SlaWarnings.SendDueAsync(default);

        // Critical has a 4 hour target, which 6h 24m has already passed.
        await host.Workflow.ChangePriorityAsync(Sam, Roles.Assignee, id, new ChangePriorityDto(Priority.Critical, "The whole floor is affected.", null), default);
        await host.SlaWarnings.SendDueAsync(default);

        Assert.Equal([$"SlaAtRisk {Sam}", $"SlaOverdue {Sam}"], Warnings(host));
        Assert.Contains("passed its 4h target 2h 24m ago", host.Outbox.Sent[^1].Message.HtmlBody);
    }
}
