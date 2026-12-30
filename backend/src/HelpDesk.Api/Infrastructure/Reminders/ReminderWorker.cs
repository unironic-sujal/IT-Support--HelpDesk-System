using HelpDesk.Api.Services;

namespace HelpDesk.Api.Infrastructure.Reminders;

/// <summary>
/// Checks for reminders that are due, once at start and then every few minutes: requests that became at risk or overdue,
/// approvals that have waited too long (US-9.6) and questions support is still waiting for the Requester to answer. The work
/// itself is in <see cref="ISlaWarningService"/>, <see cref="IApprovalReminderService"/> and <see cref="IReplyReminderService"/>.
/// A failed check is logged, the other checks still run, and the next round still runs.
/// </summary>
public sealed class ReminderWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<ReminderWorker> logger) : BackgroundService
{
    /// <summary>Short, because a Critical request has less than an hour left when it becomes at risk.</summary>
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Reminders:Enabled", true))
        {
            return;
        }

        var minutes = configuration.GetValue("Reminders:IntervalMinutes", (int)DefaultInterval.TotalMinutes);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, minutes)), clock);

        try
        {
            do
            {
                await RunOnceAsync<ISlaWarningService>(service => service.SendDueAsync(stoppingToken), "service level", stoppingToken);
                await RunOnceAsync<IApprovalReminderService>(service => service.SendDueAsync(stoppingToken), "approval", stoppingToken);
                await RunOnceAsync<IReplyReminderService>(service => service.SendDueAsync(stoppingToken), "reply", stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is shutting down.
        }
    }

    private async Task RunOnceAsync<TService>(Func<TService, Task<int>> check, string kind, CancellationToken stoppingToken)
        where TService : notnull
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await check(scope.ServiceProvider.GetRequiredService<TService>());
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The {Kind} reminder check failed; it will run again at the next interval", kind);
        }
    }
}
