namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// One line in a person's notification bell: something happened to a request they are part of. It is the in-app twin of an
/// email (or, for a comment, the only notice) and is only ever read by its owner. It holds plain text, never a secret.
/// </summary>
public class Notification
{
    public long Id { get; set; }

    /// <summary>Who the line is for.</summary>
    public int UserId { get; set; }

    public ApplicationUser? User { get; set; }

    /// <summary>The event, such as <c>Assigned</c> or <c>CommentAdded</c>. Used for the icon.</summary>
    public string Type { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Body { get; set; }

    public int? RequestId { get; set; }

    public Request? Request { get; set; }

    /// <summary>The request's reference and title as they were when it happened.</summary>
    public string? Reference { get; set; }

    public string? RequestTitle { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
