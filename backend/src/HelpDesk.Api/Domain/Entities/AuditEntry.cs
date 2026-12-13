namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// One append-only record of something an Admin did to an account (US-2.3 AC3): who, what, to whom and when.
/// Passwords and other secrets are never written here.
/// </summary>
public class AuditEntry
{
    public long Id { get; set; }

    public int? ActorId { get; set; }

    public ApplicationUser? Actor { get; set; }

    /// <summary>A short code such as <c>UserCreated</c> or <c>PasswordSet</c>.</summary>
    public string Action { get; set; } = string.Empty;

    public int? TargetUserId { get; set; }

    public ApplicationUser? TargetUser { get; set; }

    public string? Detail { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public static class AuditActions
{
    public const string UserCreated = "UserCreated";
    public const string UserUpdated = "UserUpdated";
    public const string UserDeactivated = "UserDeactivated";
    public const string UserReactivated = "UserReactivated";
    public const string UserUnlocked = "UserUnlocked";
    public const string PasswordSet = "PasswordSet";
}
