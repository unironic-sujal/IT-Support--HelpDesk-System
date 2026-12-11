namespace HelpDesk.Api.Infrastructure.Email;

/// <summary>
/// Sends the queued emails one by one. A failed email is logged (event, reference, recipient id) and the next one
/// is still sent (US-13.4 AC2, AC3). Each send has a time limit so a stuck mail server cannot block the queue.
/// </summary>
public sealed class EmailDispatcher(
    ChannelEmailOutbox outbox,
    IEmailService email,
    ILogger<EmailDispatcher> logger) : BackgroundService
{
    internal static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var item in outbox.Reader.ReadAllAsync(stoppingToken))
            {
                await SendAsync(item, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is shutting down.
        }
    }

    private async Task SendAsync(OutboundEmail item, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(SendTimeout);

        try
        {
            await email.SendAsync(item.Message, timeout.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            // The exception type and message only: the email body and the address never go into the log.
            logger.LogWarning(
                "Email {Event} for {Reference} to user {RecipientId} could not be sent: {Reason}",
                item.Event,
                item.Reference,
                item.RecipientId,
                $"{exception.GetType().Name}: {exception.Message}");
        }
    }
}
