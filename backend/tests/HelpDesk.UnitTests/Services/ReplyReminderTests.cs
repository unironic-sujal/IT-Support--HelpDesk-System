using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ReplyReminderTests
{
    // The host clock starts on Tuesday 1 December 2026 at 09:00 UTC.
    private static async Task<(WorkflowTestHost Host, int Id)> HoldAsync(HoldReason reason = HoldReason.Information)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await AskAsync(host, id, reason);
        host.Outbox.Sent.Clear();
        return (host, id);
    }

    private static Task AskAsync(WorkflowTestHost host, int id, HoldReason reason = HoldReason.Information) =>
        host.Workflow.ChangeStatusAsync(
            Sam,
            Roles.Assignee,
            id,
            new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, reason, "Which laptop model is it?", null),
            default);

    private static IEnumerable<string> Reminders(WorkflowTestHost host) =>
        host.Outbox.Sent.Where(mail => mail.Event == "ReplyReminder").Select(mail => mail.Message.To.ToString());

    [Fact]
    public async Task Nothing_is_sent_before_two_working_days_have_passed()
    {
        var (host, _) = await HoldAsync();

        host.Clock.Advance(TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1)); // Thursday 08:59

        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));
        Assert.Empty(Reminders(host));
    }

    [Fact]
    public async Task The_requester_gets_one_email_and_one_bell_line_after_two_working_days()
    {
        var (host, id) = await HoldAsync();
        host.Clock.Advance(TimeSpan.FromDays(2)); // Thursday 09:00

        var sent = await host.ReplyReminders.SendDueAsync(default);

        Assert.Equal(1, sent);
        var mail = Assert.Single(host.Outbox.Sent, item => item.Event == "ReplyReminder");
        Assert.Equal($"{Ravi}@helpdesk.local", mail.Message.To.ToString());
        Assert.Contains("Reminder: support is waiting for your reply", mail.Message.Subject);
        Assert.Contains("Which laptop model is it?", mail.Message.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{id}", mail.Message.HtmlBody);
        var bell = await host.Db.Notifications.SingleAsync(item => item.UserId == Ravi && item.Type == "ReplyReminder");
        Assert.Equal("Support is still waiting for your reply", bell.Title);
        Assert.Equal(id, bell.RequestId);
        var recorded = await host.Db.ReplyReminders.SingleAsync();
        Assert.Equal(host.Clock.GetUtcNow(), recorded.SentAt);
    }

    [Fact]
    public async Task A_hold_is_reminded_once_however_often_the_check_runs()
    {
        var (host, _) = await HoldAsync();
        host.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));
        host.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));

        Assert.Single(Reminders(host));
    }

    [Fact]
    public async Task The_weekend_does_not_count()
    {
        var host = await CreateAsync();
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero)); // Friday
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await AskAsync(host, id);
        host.Outbox.Sent.Clear();

        host.Clock.Advance(TimeSpan.FromDays(3)); // Monday 10:00: one working day
        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));

        host.Clock.Advance(TimeSpan.FromDays(1)); // Tuesday 10:00: two working days
        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));
    }

    [Fact]
    public async Task A_requester_who_has_answered_since_the_hold_is_not_reminded()
    {
        var (host, id) = await HoldAsync();
        host.Clock.Advance(TimeSpan.FromHours(5));
        await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("It is a ThinkPad T14.", false), default);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));
        Assert.Empty(Reminders(host));
    }

    [Fact]
    public async Task What_the_requester_wrote_before_the_hold_is_not_an_answer()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("Any news?", false), default);
        host.Clock.Advance(TimeSpan.FromHours(1));
        await AskAsync(host, id);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));
    }

    [Theory]
    [InlineData(HoldReason.ThirdParty)]
    [InlineData(HoldReason.Approval)]
    public async Task A_hold_that_does_not_wait_for_the_requester_is_never_reminded(HoldReason reason)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await AskAsync(host, id, reason);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromDays(5));

        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));
        Assert.Empty(Reminders(host));
    }

    [Fact]
    public async Task A_request_that_carried_on_is_not_reminded()
    {
        var (host, id) = await HoldAsync();
        host.Clock.Advance(TimeSpan.FromDays(1));
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(0, await host.ReplyReminders.SendDueAsync(default));
    }

    [Fact]
    public async Task A_later_hold_on_the_same_request_is_a_new_hold_and_is_reminded_again()
    {
        var (host, id) = await HoldAsync();
        host.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));

        host.Clock.Advance(TimeSpan.FromHours(1));
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromHours(1));
        await AskAsync(host, id);
        host.Clock.Advance(TimeSpan.FromDays(4)); // from Thursday 11:00 to Monday 11:00: two working days

        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));
        Assert.Equal(2, await host.Db.ReplyReminders.CountAsync());
    }

    [Fact]
    public async Task One_request_is_reminded_and_the_rest_are_left_alone()
    {
        var (host, id) = await HoldAsync();
        var other = await host.RaiseHardwareAsync();
        await host.StartAsync(other); // in progress, never held
        host.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(1, await host.ReplyReminders.SendDueAsync(default));

        Assert.Equal(id, (await host.Db.ReplyReminders.SingleAsync()).RequestId);
    }
}
