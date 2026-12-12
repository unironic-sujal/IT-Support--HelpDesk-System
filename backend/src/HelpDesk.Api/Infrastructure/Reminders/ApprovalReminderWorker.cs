using HelpDesk.Api.Services;

namespace HelpDesk.Api.Infrastructure.Reminders;

/// <summary>
/// Checks for approvals that have waited too long, once at start and then every few minutes (US-9.6). The work itself is in
/// <see cref="IApprovalReminderService"/>. A failed check is logged and the next one still runs.
/// </summary>
public sealed class ApprovalReminderWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<ApprovalReminderWorker> logger) : BackgroundService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(15);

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
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is shutting down.
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IApprovalReminderService>().SendDueAsync(stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The approval reminder check failed; it will run again at the next interval");
        }
    }
}
