namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// How satisfied the Requester was with the resolution of their request: 1 to 5 and an optional comment. There is at most
/// one per request. The Requester may change it while the request stays resolved. Reopening the request removes it, because
/// the next resolution deserves a fresh answer; the history keeps what was said.
/// </summary>
public class RequestRating
{
    public int RequestId { get; set; }

    public Request? Request { get; set; }

    /// <summary>1 (very unhappy) to 5 (very happy).</summary>
    public byte Score { get; set; }

    /// <summary>Plain text, up to 500 characters.</summary>
    public string? Comment { get; set; }

    public DateTimeOffset RatedAt { get; set; }
}
