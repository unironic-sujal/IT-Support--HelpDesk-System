using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>One append-only comment on a request. Internal notes are never shown to a Requester (DD-20).</summary>
public class RequestComment
{
    public int Id { get; set; }

    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public int AuthorId { get; set; }

    public ApplicationUser? Author { get; set; }

    public string Body { get; set; } = string.Empty;

    public bool IsInternal { get; set; }

    /// <summary>A reply, or the words that went with a hold, a resolution or a rejection. An internal note is always a reply.</summary>
    public CommentKind Kind { get; set; }

    /// <summary>Why the request was put on hold. Set when, and only when, the kind is OnHold.</summary>
    public HoldReason? HoldReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
