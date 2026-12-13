namespace HelpDesk.Api.Dtos;

/// <summary>Filters and paging of the Admin's audit log (US-2.3 AC3, US-3.3).</summary>
public sealed class AuditLogQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 25;

    /// <summary><c>users</c> for account changes, <c>catalog</c> for category and sub-category changes. Empty means both.</summary>
    public string? Area { get; set; }

    /// <summary>One action code such as <c>PasswordSet</c>. Empty means every action.</summary>
    public string? Action { get; set; }

    /// <summary>First day to include, in UTC.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Last day to include, in UTC.</summary>
    public DateOnly? To { get; set; }

    /// <summary>Looks in the detail text and in the names of the Admin and of the person it was done to.</summary>
    public string? Search { get; set; }
}

/// <summary>One line of the audit log. It never carries a password or any other secret.</summary>
public sealed record AuditLogEntryDto(
    long Id,
    string Action,
    string Area,
    string? ActorName,
    string? TargetName,
    string? Subject,
    string? Detail,
    DateTimeOffset CreatedAt);

public sealed record AuditLogExport(byte[] Content, string FileName, int RowCount, bool Truncated);
