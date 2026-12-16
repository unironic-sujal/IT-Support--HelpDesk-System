namespace HelpDesk.Api.Dtos;

/// <summary>Filters and paging of the Admin's user list (US-2.1 AC4).</summary>
public sealed class UserListQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 10;

    /// <summary>Requester, Assignee or Admin. Empty means every role.</summary>
    public string? Role { get; set; }

    public bool? IsActive { get; set; }

    /// <summary>Only locked accounts.</summary>
    public bool? IsLocked { get; set; }

    public string? Search { get; set; }
}

/// <summary>A row of the user list and the answer of every user action. It never carries a password.</summary>
public sealed record UserDto(
    int Id,
    string FullName,
    string Email,
    string Role,
    string? Department,
    bool IsActive,
    bool IsAvailable,
    int? ReportingManagerId,
    string? ReportingManagerName,
    bool IsLocked,
    DateTimeOffset? LockoutEnd,
    int FailedAttempts,
    int MaxFailedAttempts,
    DateTimeOffset CreatedAt,
    bool MustChangePassword);

/// <summary>The counts above the user list.</summary>
public sealed record UserSummaryDto(int Total, int Active, int Inactive, int Locked, int Admins, int Assignees, int Requesters);

/// <summary>An active person who can be picked, such as a reporting manager.</summary>
public sealed record UserOptionDto(int Id, string FullName, string Email, string Role);

public sealed record CreateUserDto(
    string FullName,
    string Email,
    string Role,
    string? Department,
    int? ReportingManagerId,
    string Password,
    bool IsActive = true);

public sealed record UpdateUserDto(
    string FullName,
    string Email,
    string Role,
    string? Department,
    int? ReportingManagerId,
    bool IsActive);

public sealed record SetPasswordDto(string NewPassword);

/// <summary>One line of an account's activity: what an Admin did, and when.</summary>
public sealed record AuditEntryDto(long Id, string Action, string? ActorName, string? Detail, DateTimeOffset CreatedAt);
