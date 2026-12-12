using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ApprovalReminderTests
{
    // The host clock starts on Tuesday 1 December 2026 at 09:00 UTC.
    private static async Task<(WorkflowTestHost Host, int Id)> RaiseAsync(int requester = Ravi)
    {
        var host = await CreateAsync();
        var created = await host.RaiseVpnAsync(requester);
        host.Outbox.Sent.Clear();
        return (host, created.Id);
    }

    private static IEnumerable<string> Reminders(WorkflowTestHost host) => host.Outbox.Sent.Where(mail => mail.Event == "ApprovalReminder").Select(mail => mail.Message.To.ToString());

    [Fact]
    public async Task Nothing_is_sent_before_two_working_days_have_passed()
    {
        var (host, _) = await RaiseAsync();

        host.Clock.Advance(TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1)); // Thursday 08:59

        Assert.Equal(0, await host.Reminders.SendDueAsync(default));
        Assert.Empty(Reminders(host));
    }

    [Fact]
    public async Task The_manager_gets_one_reminder_after_two_working_days()
    {
        var (host, id) = await RaiseAsync();
        host.Clock.Advance(TimeSpan.FromDays(2)); // Thursday 09:00

        var sent = await host.Reminders.SendDueAsync(default);

        Assert.Equal(1, sent);
        var mail = Assert.Single(host.Outbox.Sent, item => item.Event == "ApprovalReminder");
        Assert.Contains("Reminder: approval needed for Ravi Requester", mail.Message.Subject);
        Assert.Equal("106@helpdesk.local", mail.Message.To.ToString());
        Assert.Contains("/requests/" + id, mail.Message.HtmlBody);
        var approval = await host.Db.RequestApprovals.SingleAsync();
        Assert.Equal(host.Clock.GetUtcNow(), approval.ReminderSentAt);
    }

    [Fact]
    public async Task The_weekend_does_not_count()
    {
        var host = await CreateAsync();
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero)); // Friday
        await host.RaiseVpnAsync();
        host.Outbox.Sent.Clear();

        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)); // Monday: only one working day
        Assert.Equal(0, await host.Reminders.SendDueAsync(default));

        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero)); // Tuesday: the second
        Assert.Equal(1, await host.Reminders.SendDueAsync(default));
    }

    [Fact]
    public async Task It_is_sent_once_however_often_the_job_runs()
    {
        var (host, _) = await RaiseAsync();
        host.Clock.Advance(TimeSpan.FromDays(10));

        Assert.Equal(1, await host.Reminders.SendDueAsync(default));
        Assert.Equal(0, await host.Reminders.SendDueAsync(default));
        host.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(0, await host.Reminders.SendDueAsync(default));

        Assert.Single(Reminders(host));
    }

    [Fact]
    public async Task A_decided_approval_gets_no_reminder()
    {
        var (host, id) = await RaiseAsync();
        await host.Approvals.RejectAsync(Meera, Roles.Requester, id, new RejectRequestDto("No.", null), default);
        host.Outbox.Sent.Clear();
        host.Clock.Advance(TimeSpan.FromDays(10));

        Assert.Equal(0, await host.Reminders.SendDueAsync(default));
        Assert.Empty(host.Outbox.Sent);
    }

    [Fact]
    public async Task A_request_with_no_manager_reminds_every_active_Admin()
    {
        var (host, _) = await RaiseAsync(Priya);
        host.Clock.Advance(TimeSpan.FromDays(3));

        await host.Reminders.SendDueAsync(default);

        Assert.Equal(["104@helpdesk.local"], Reminders(host));
    }

    [Fact]
    public async Task One_failing_approval_does_not_stop_the_others()
    {
        var (host, first) = await RaiseAsync();
        var second = (await host.RaiseVpnAsync(Priya)).Id;
        host.Clock.Advance(TimeSpan.FromDays(3));

        var notifier = new Mock<IRequestNotifier>();
        notifier.Setup(item => item.ApprovalReminderAsync(first, It.IsAny<int>())).ThrowsAsync(new InvalidOperationException("boom"));
        var service = new ApprovalReminderService(host.Db, SettingsFor(), host.Clock, notifier.Object, NullLogger<ApprovalReminderService>.Instance);

        var sent = await service.SendDueAsync(default);

        Assert.Equal(1, sent);
        notifier.Verify(item => item.ApprovalReminderAsync(second, It.IsAny<int>()), Times.Once);
        Assert.All(await host.Db.RequestApprovals.ToListAsync(), approval => Assert.NotNull(approval.ReminderSentAt));
    }

    [Fact]
    public async Task The_pending_list_flags_an_approval_that_has_waited_too_long()
    {
        var (host, _) = await RaiseAsync();

        Assert.False(Assert.Single(await host.Approvals.GetPendingAsync(Meera, Roles.Requester, default)).IsOverdue);

        host.Clock.Advance(TimeSpan.FromDays(2));

        Assert.True(Assert.Single(await host.Approvals.GetPendingAsync(Meera, Roles.Requester, default)).IsOverdue);
    }

    private static ISettingsService SettingsFor()
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays)).Returns(2);
        settings.Setup(s => s.GetString(SettingKeys.CalendarWorkingDays)).Returns("Mon,Tue,Wed,Thu,Fri");
        return settings.Object;
    }
}
