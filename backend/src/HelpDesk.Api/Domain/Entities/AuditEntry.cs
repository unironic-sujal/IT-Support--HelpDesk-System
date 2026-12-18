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

    /// <summary>What a catalogue change was about: <c>Category</c> or <c>SubCategory</c>. Empty for account entries.</summary>
    public string? SubjectType { get; set; }

    public int? SubjectId { get; set; }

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
    public const string PasswordChanged = "PasswordChanged";
    public const string PasswordReset = "PasswordReset";
    public const string SubCategoryCreated = "SubCategoryCreated";
    public const string SubCategoryUpdated = "SubCategoryUpdated";
    public const string SubCategoryDeactivated = "SubCategoryDeactivated";
    public const string SubCategoryReactivated = "SubCategoryReactivated";
    public const string SubCategoryDeleted = "SubCategoryDeleted";
    public const string CategoryUpdated = "CategoryUpdated";
    public const string CategoryDeactivated = "CategoryDeactivated";
    public const string CategoryReactivated = "CategoryReactivated";

    public static readonly IReadOnlyList<string> All =
    [
        UserCreated, UserUpdated, UserDeactivated, UserReactivated, UserUnlocked, PasswordSet, PasswordChanged, PasswordReset,
        SubCategoryCreated, SubCategoryUpdated, SubCategoryDeactivated, SubCategoryReactivated, SubCategoryDeleted,
        CategoryUpdated, CategoryDeactivated, CategoryReactivated,
    ];

    public const string SubCategorySubject = "SubCategory";
    public const string CategorySubject = "Category";
}
