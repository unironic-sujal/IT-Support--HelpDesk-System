using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>
/// Creates the seed users, then their reporting-manager links, then the assignee links.
/// Safe to run on every startup: it only adds what is missing.
/// </summary>
public sealed class DbSeeder(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    TimeProvider clock,
    IConfiguration configuration,
    ILogger<DbSeeder> logger)
{
    private const string Admin = "admin@helpdesk.local";
    private const string Meera = "meera.manager@helpdesk.local";
    private const string Ravi = "ravi.requester@helpdesk.local";
    private const string Priya = "priya.requester@helpdesk.local";
    private const string Sam = "sam.assignee@helpdesk.local";
    private const string Neha = "neha.assignee@helpdesk.local";
    private const string Omar = "omar.assignee@helpdesk.local";

    private static readonly SeedUser[] SeedUsers =
    [
        new(Admin, "Asha Admin", Roles.Admin, Meera, "IT Operations"),
        new(Meera, "Meera Manager", Roles.Requester, Admin, "Engineering"),
        new(Ravi, "Ravi Requester", Roles.Requester, Meera, "Engineering"),
        new(Priya, "Priya Requester", Roles.Requester, Meera, "Engineering"),
        new(Sam, "Sam Assignee", Roles.Assignee, Admin, "End-user Computing"),
        new(Neha, "Neha Assignee", Roles.Assignee, Admin, "Network & Access"),
        new(Omar, "Omar Assignee", Roles.Assignee, Admin, "Infrastructure"),
    ];

    /// <summary>Sub-category id (see SeedData) mapped to the Assignees who handle it.</summary>
    private static readonly Dictionary<int, string[]> AssigneeLinks = new()
    {
        [1] = [Sam, Omar],
        [2] = [Sam, Omar],
        [3] = [Neha, Omar],
        [4] = [Neha, Omar],
        [5] = [Neha, Omar],
        [6] = [Sam, Neha],
        [7] = [Neha, Omar],
        [8] = [Sam, Omar],
        [9] = [Sam, Omar],
    };

    /// <summary>The emails of the seed users, so a test reset can tell them from users made through the screens.</summary>
    public static IReadOnlyList<string> SeedEmails { get; } = SeedUsers.Select(seed => seed.Email).ToList();

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await CreateUsersAsync();
        var usersByEmail = await ApplyReportingManagersAsync(cancellationToken);
        await InsertAssigneeLinksAsync(usersByEmail, cancellationToken);
    }

    private async Task CreateUsersAsync()
    {
        foreach (var seed in SeedUsers)
        {
            if (await userManager.FindByEmailAsync(seed.Email) is not null)
            {
                continue;
            }

            var user = new ApplicationUser
            {
                UserName = seed.Email,
                Email = seed.Email,
                EmailConfirmed = true,
                FullName = seed.FullName,
                IsActive = true,
                IsAvailable = true,
                CreatedAt = clock.GetUtcNow(),
            };

            EnsureSucceeded(await userManager.CreateAsync(user, PasswordFor(seed.Role)), $"create seed user {seed.Email}");
            EnsureSucceeded(await userManager.AddToRoleAsync(user, seed.Role), $"add {seed.Email} to role {seed.Role}");

            logger.LogInformation("Created seed user {Email} in role {Role}", seed.Email, seed.Role);
        }
    }

    private async Task<Dictionary<string, ApplicationUser>> ApplyReportingManagersAsync(CancellationToken cancellationToken)
    {
        var emails = SeedUsers.Select(seed => seed.Email).ToArray();
        var usersByEmail = await db.Users
            .Where(user => emails.Contains(user.Email!))
            .ToDictionaryAsync(user => user.Email!, cancellationToken);

        foreach (var seed in SeedUsers)
        {
            var user = usersByEmail[seed.Email];
            var managerId = usersByEmail[seed.ManagerEmail].Id;
            if (user.ReportingManagerId != managerId)
            {
                user.ReportingManagerId = managerId;
                user.UpdatedAt = clock.GetUtcNow();
            }

            if (string.IsNullOrWhiteSpace(user.Department))
            {
                user.Department = seed.Department;
                user.UpdatedAt = clock.GetUtcNow();
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return usersByEmail;
    }

    private async Task InsertAssigneeLinksAsync(Dictionary<string, ApplicationUser> usersByEmail, CancellationToken cancellationToken)
    {
        var existing = await db.AssigneeSubCategories
            .Select(link => new { link.AssigneeId, link.SubCategoryId })
            .ToListAsync(cancellationToken);
        var known = existing.Select(link => (link.AssigneeId, link.SubCategoryId)).ToHashSet();

        foreach (var (subCategoryId, emails) in AssigneeLinks)
        {
            foreach (var email in emails)
            {
                var assigneeId = usersByEmail[email].Id;
                if (known.Add((assigneeId, subCategoryId)))
                {
                    db.AssigneeSubCategories.Add(new AssigneeSubCategory
                    {
                        AssigneeId = assigneeId,
                        SubCategoryId = subCategoryId,
                        CreatedAt = clock.GetUtcNow(),
                    });
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private string PasswordFor(string role)
    {
        var key = $"Seed:{role}Password";
        var password = configuration[key];
        return string.IsNullOrWhiteSpace(password)
            ? throw new InvalidOperationException($"{key} is not set. Add it to user-secrets or the environment (Seed__{role}Password).")
            : password;
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Could not {action}: {string.Join("; ", result.Errors.Select(error => error.Description))}");
        }
    }

    private sealed record SeedUser(string Email, string FullName, string Role, string ManagerEmail, string Department);
}
