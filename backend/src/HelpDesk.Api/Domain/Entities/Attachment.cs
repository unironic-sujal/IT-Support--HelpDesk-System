namespace HelpDesk.Api.Domain.Entities;

/// <summary>A file attached to a request. The bytes live outside the web root under a random stored name.</summary>
public class Attachment
{
    public int Id { get; set; }

    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public int UploadedById { get; set; }

    public ApplicationUser? UploadedBy { get; set; }

    /// <summary>The name the user gave the file, cleaned of path characters. Shown only as data.</summary>
    public string OriginalFileName { get; set; } = string.Empty;

    /// <summary>A random GUID plus the extension. Never taken from the user.</summary>
    public string StoredFileName { get; set; } = string.Empty;

    /// <summary>Detected from the file contents, not from what the browser claimed.</summary>
    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
