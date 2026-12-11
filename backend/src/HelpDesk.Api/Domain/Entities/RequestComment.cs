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

    public DateTimeOffset CreatedAt { get; set; }
}
