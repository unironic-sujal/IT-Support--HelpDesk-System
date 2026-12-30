using HelpDesk.Api.Infrastructure.Reminders;
using HelpDesk.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class ReminderWorkerTests
{
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "The worker did not do the expected work in time.");
    }

    private static ReminderWorker Create(
        Mock<IApprovalReminderService> approvals,
        Mock<IReplyReminderService> replies,
        FakeTimeProvider clock,
        Dictionary<string, string?>? settings = null,
        Mock<ISlaWarningService>? warnings = null)
    {
        var services = new ServiceCollection()
            .AddScoped(_ => approvals.Object)
            .AddScoped(_ => replies.Object)
            .AddScoped(_ => (warnings ?? new Mock<ISlaWarningService>()).Object)
            .BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? new Dictionary<string, string?> { ["Reminders:IntervalMinutes"] = "15" }).Build();
        return new ReminderWorker(services.GetRequiredService<IServiceScopeFactory>(), configuration, clock, NullLogger<ReminderWorker>.Instance);
    }

    [Fact]
    public async Task It_checks_both_kinds_at_start_and_then_at_every_interval()
    {
        var approvalCalls = 0;
        var replyCalls = 0;
        var approvals = new Mock<IApprovalReminderService>();
        approvals.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0).Callback(() => Interlocked.Increment(ref approvalCalls));
        var replies = new Mock<IReplyReminderService>();
        replies.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0).Callback(() => Interlocked.Increment(ref replyCalls));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(approvals, replies, clock);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref approvalCalls) == 1 && Volatile.Read(ref replyCalls) == 1);

        clock.Advance(TimeSpan.FromMinutes(15));
        await WaitForAsync(() => Volatile.Read(ref approvalCalls) == 2 && Volatile.Read(ref replyCalls) == 2);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task A_failed_check_is_survived_and_the_next_one_runs()
    {
        var calls = 0;
        var approvals = new Mock<IApprovalReminderService>();
        approvals
            .Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("database down") : Task.FromResult(0));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(approvals, new Mock<IReplyReminderService>(), clock);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref calls) == 1);
        clock.Advance(TimeSpan.FromMinutes(15));
        await WaitForAsync(() => Volatile.Read(ref calls) == 2);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task A_failing_approval_check_does_not_stop_the_reply_check()
    {
        var replyCalls = 0;
        var approvals = new Mock<IApprovalReminderService>();
        approvals.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database down"));
        var replies = new Mock<IReplyReminderService>();
        replies.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0).Callback(() => Interlocked.Increment(ref replyCalls));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(approvals, replies, clock);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref replyCalls) == 1);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task The_service_level_check_runs_every_five_minutes_unless_set_and_its_failure_does_not_stop_the_others()
    {
        var warningCalls = 0;
        var replyCalls = 0;
        var warnings = new Mock<ISlaWarningService>();
        warnings
            .Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref warningCalls) == 1 ? throw new InvalidOperationException("database down") : Task.FromResult(0));
        var replies = new Mock<IReplyReminderService>();
        replies.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0).Callback(() => Interlocked.Increment(ref replyCalls));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(new Mock<IApprovalReminderService>(), replies, clock, [], warnings);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref warningCalls) == 1 && Volatile.Read(ref replyCalls) == 1);
        clock.Advance(TimeSpan.FromMinutes(5));
        await WaitForAsync(() => Volatile.Read(ref warningCalls) == 2 && Volatile.Read(ref replyCalls) == 2);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task It_does_nothing_when_switched_off()
    {
        var approvals = new Mock<IApprovalReminderService>();
        var replies = new Mock<IReplyReminderService>();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(approvals, replies, clock, new() { ["Reminders:Enabled"] = "false" });

        await worker.StartAsync(default);
        clock.Advance(TimeSpan.FromHours(1));
        await worker.StopAsync(default);

        approvals.Verify(item => item.SendDueAsync(It.IsAny<CancellationToken>()), Times.Never);
        replies.Verify(item => item.SendDueAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
