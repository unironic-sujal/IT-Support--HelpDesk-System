using Microsoft.AspNetCore.Identity;

namespace HelpDesk.Api.Domain.Entities;

public class ApplicationUser : IdentityUser<int>
{
    public string FullName { get; set; } = string.Empty;

    public string? Department { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsAvailable { get; set; } = true;

    /// <summary>Time this Assignee last received a request. Null means never assigned (DD-17 tie-break).</summary>
    public DateTimeOffset? LastAssignedAt { get; set; }

    public int? ReportingManagerId { get; set; }

    public ApplicationUser? ReportingManager { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}
