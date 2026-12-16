namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// A reminder sent to a Requester whose answer support is waiting for. It is kept so that one hold is reminded once, even
/// after a restart or with a second instance: the key is the request and the moment the hold began, so a later hold on the
/// same request is a new hold and may be reminded again.
/// </summary>
public class ReplyReminder
{
    public int RequestId { get; set; }

    public Request? Request { get; set; }

    /// <summary>When support put the request on hold to ask the question.</summary>
    public DateTimeOffset HoldStartedAt { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
