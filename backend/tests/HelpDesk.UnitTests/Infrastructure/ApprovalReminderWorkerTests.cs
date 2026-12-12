using HelpDesk.Api.Infrastructure.Reminders;
using HelpDesk.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class ApprovalReminderWorkerTests
{
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "The worker did not do the expected work in time.");
    }

    private static ApprovalReminderWorker Create(Mock<IApprovalReminderService> service, FakeTimeProvider clock, Dictionary<string, string?>? settings = null)
    {
        var services = new ServiceCollection().AddScoped(_ => service.Object).BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? new Dictionary<string, string?> { ["Reminders:IntervalMinutes"] = "15" }).Build();
        return new ApprovalReminderWorker(services.GetRequiredService<IServiceScopeFactory>(), configuration, clock, NullLogger<ApprovalReminderWorker>.Instance);
    }

    [Fact]
    public async Task It_checks_at_start_and_then_at_every_interval()
    {
        var calls = 0;
        var service = new Mock<IApprovalReminderService>();
        service.Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0).Callback(() => Interlocked.Increment(ref calls));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(service, clock);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref calls) == 1);

        clock.Advance(TimeSpan.FromMinutes(15));
        await WaitForAsync(() => Volatile.Read(ref calls) == 2);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task A_failed_check_is_survived_and_the_next_one_runs()
    {
        var calls = 0;
        var service = new Mock<IApprovalReminderService>();
        service
            .Setup(item => item.SendDueAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("database down") : Task.FromResult(0));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(service, clock);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref calls) == 1);
        clock.Advance(TimeSpan.FromMinutes(15));
        await WaitForAsync(() => Volatile.Read(ref calls) == 2);

        await worker.StopAsync(default);
    }

    [Fact]
    public async Task It_does_nothing_when_switched_off()
    {
        var service = new Mock<IApprovalReminderService>();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var worker = Create(service, clock, new() { ["Reminders:Enabled"] = "false" });

        await worker.StartAsync(default);
        clock.Advance(TimeSpan.FromHours(1));
        await worker.StopAsync(default);

        service.Verify(item => item.SendDueAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
