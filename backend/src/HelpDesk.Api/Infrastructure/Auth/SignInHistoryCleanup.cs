using HelpDesk.Api.Services;

namespace HelpDesk.Api.Infrastructure.Auth;

/// <summary>Deletes old lines of the sign-in history, once at start and then every day. A failed round is logged and the next one still runs.</summary>
public sealed class SignInHistoryCleanup(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SignInHistoryCleanup> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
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
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ISignInHistoryService>().DeleteOldAsync(stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Old lines of the sign-in history could not be deleted; the next round is in a day");
        }
    }
}
