using System.Threading.Channels;

namespace HelpDesk.Api.Infrastructure.Email;

/// <summary>
/// One email waiting to be sent, with what the log may say about it when it fails: the event, the request
/// reference and the recipient's user id. Never the body (US-13.4 AC2).
/// </summary>
public sealed record OutboundEmail(EmailMessage Message, string Event, string Reference, int? RecipientId);

/// <summary>
/// Where the automation drops emails. Putting one in never fails and never waits for the mail server, so a slow
/// or broken SMTP host cannot delay or break the action that caused the email (US-13.4 AC1).
/// </summary>
public interface IEmailOutbox
{
    void Enqueue(OutboundEmail email);
}

/// <summary>An in-memory queue read by <see cref="EmailDispatcher"/>.</summary>
public sealed class ChannelEmailOutbox(ILogger<ChannelEmailOutbox> logger) : IEmailOutbox
{
    private readonly Channel<OutboundEmail> channel = Channel.CreateBounded<OutboundEmail>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ChannelReader<OutboundEmail> Reader => channel.Reader;

    public void Enqueue(OutboundEmail email)
    {
        if (!channel.Writer.TryWrite(email))
        {
            logger.LogWarning("Email {Event} for {Reference} to user {RecipientId} was dropped: the queue is full", email.Event, email.Reference, email.RecipientId);
        }
    }
}
