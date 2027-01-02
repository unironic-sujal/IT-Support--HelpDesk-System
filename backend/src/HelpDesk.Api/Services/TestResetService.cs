using HelpDesk.Api.Data;
using HelpDesk.Api.Data.Seed;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Services.Attachments;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ITestResetService
{
    Task ResetAsync(CancellationToken cancellationToken);
}

/// <summary>Puts the database back to the seeded state. Reachable only when Features:TestEndpoints is on.</summary>
public sealed class TestResetService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    DbSeeder seeder,
    IConfiguration configuration,
    IAttachmentStorage storage,
    TimeProvider clock,
    ILogger<TestResetService> logger) : ITestResetService
{
    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        // Children first. Add each new table here when a later sprint creates it.
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM SignInEvents; DELETE FROM PasswordResetTokens; DELETE FROM RevokedTokens; DELETE FROM Notifications; DELETE FROM AiInteractions; DELETE FROM RequestRatings; DELETE FROM AuditEntries; DELETE FROM Attachments; DELETE FROM RequestApprovals; DELETE FROM ReplyReminders; DELETE FROM SlaWarnings; DELETE FROM ReassignAsks; DELETE FROM RequestComments; DELETE FROM RequestHistory; DELETE FROM Requests; ALTER SEQUENCE dbo.RequestNumberSeq RESTART WITH 1;",
            cancellationToken);

        storage.Clear();

        await RemoveUsersMadeInTestsAsync(cancellationToken);
        await RestoreCatalogAsync(cancellationToken);

        await db.Database.ExecuteSqlRawAsync(
            "UPDATE AspNetUsers SET AccessFailedCount = 0, LockoutEnd = NULL, LastAssignedAt = NULL, IsActive = 1, IsAvailable = 1, MustChangePassword = 0;",
            cancellationToken);

        await seeder.SeedAsync(cancellationToken);
        await EnsureTestOnlyUsersAsync(cancellationToken);

        logger.LogWarning("Test data reset executed");
    }

    /// <summary>Sub-categories an Admin added and edits to the seeded category and sub-categories go back to the seed.</summary>
    private async Task RestoreCatalogAsync(CancellationToken cancellationToken)
    {
        var seededIds = SeedData.SubCategories.Select(item => item.Id).ToList();
        await db.AssigneeSubCategories.Where(link => !seededIds.Contains(link.SubCategoryId)).ExecuteDeleteAsync(cancellationToken);
        await db.SubCategories.Where(item => !seededIds.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken);

        db.ChangeTracker.Clear();
        foreach (var seed in SeedData.Categories)
        {
            var category = await db.Categories.FirstAsync(item => item.Id == seed.Id, cancellationToken);
            category.Name = seed.Name;
            category.Description = seed.Description;
            category.IsActive = seed.IsActive;
            category.UpdatedAt = null;
        }

        foreach (var seed in SeedData.SubCategories)
        {
            var subCategory = await db.SubCategories.FirstAsync(item => item.Id == seed.Id, cancellationToken);
            subCategory.Name = seed.Name;
            subCategory.Description = seed.Description;
            subCategory.DefaultPriority = seed.DefaultPriority;
            subCategory.MinimumPriority = seed.MinimumPriority;
            subCategory.RequiresApproval = seed.RequiresApproval;
            subCategory.AssetTagRule = seed.AssetTagRule;
            subCategory.DeviceTypeRule = seed.DeviceTypeRule;
            subCategory.RequiresTargetSystem = seed.RequiresTargetSystem;
            subCategory.RequiresVpnDetails = seed.RequiresVpnDetails;
            subCategory.IsOutage = seed.IsOutage;
            subCategory.IsActive = seed.IsActive;
            subCategory.SortOrder = seed.SortOrder;
            subCategory.UpdatedAt = null;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static readonly string[] TestOnlyEmails =
    [
        "tara.nomanager@helpdesk.local",
        "lock.user@helpdesk.local",
        "lena.unavailable@helpdesk.local",
    ];

    /// <summary>Accounts an Admin created while a test ran go away, so the next run can use the same emails again.</summary>
    private async Task RemoveUsersMadeInTestsAsync(CancellationToken cancellationToken)
    {
        var keep = DbSeeder.SeedEmails.Concat(TestOnlyEmails).Select(email => email.ToUpperInvariant()).ToArray();
        var extra = await db.Users.Where(user => !keep.Contains(user.NormalizedEmail!)).ToListAsync(cancellationToken);
        if (extra.Count == 0)
        {
            return;
        }

        var ids = extra.Select(user => user.Id).ToList();
        await db.AssigneeSubCategories.Where(link => ids.Contains(link.AssigneeId)).ExecuteDeleteAsync(cancellationToken);
        await db.Users.Where(user => user.ReportingManagerId != null && ids.Contains(user.ReportingManagerId.Value))
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.ReportingManagerId, (int?)null), cancellationToken);

        foreach (var user in extra)
        {
            EnsureSucceeded(await users.DeleteAsync(user), $"remove test user {user.Email}");
        }
    }

    private async Task EnsureTestOnlyUsersAsync(CancellationToken cancellationToken)
    {
        await EnsureUserAsync("tara.nomanager@helpdesk.local", "Tara NoManager", Roles.Requester, isAvailable: true);
        await EnsureUserAsync("lock.user@helpdesk.local", "Lock User", Roles.Requester, isAvailable: true);
        var lena = await EnsureUserAsync("lena.unavailable@helpdesk.local", "Lena Unavailable", Roles.Assignee, isAvailable: false);

        var linked = await db.AssigneeSubCategories
            .Where(link => link.AssigneeId == lena.Id)
            .Select(link => link.SubCategoryId)
            .ToListAsync(cancellationToken);
        var subCategoryIds = await db.SubCategories.Select(subCategory => subCategory.Id).ToListAsync(cancellationToken);

        foreach (var subCategoryId in subCategoryIds.Except(linked))
        {
            db.AssigneeSubCategories.Add(new AssigneeSubCategory
            {
                AssigneeId = lena.Id,
                SubCategoryId = subCategoryId,
                CreatedAt = clock.GetUtcNow(),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<ApplicationUser> EnsureUserAsync(string email, string fullName, string role, bool isAvailable)
    {
        var user = await users.FindByEmailAsync(email);

        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName,
                IsActive = true,
                IsAvailable = isAvailable,
                CreatedAt = clock.GetUtcNow(),
            };

            EnsureSucceeded(await users.CreateAsync(user, PasswordFor(role)), $"create test user {email}");
            EnsureSucceeded(await users.AddToRoleAsync(user, role), $"add {email} to role {role}");
        }
        else if (user.IsAvailable != isAvailable)
        {
            user.IsAvailable = isAvailable;
            EnsureSucceeded(await users.UpdateAsync(user), $"update test user {email}");
        }

        return user;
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
}
