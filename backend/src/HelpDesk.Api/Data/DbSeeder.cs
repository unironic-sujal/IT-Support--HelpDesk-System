using System.Net.Mail;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>
/// Creates the seed users, then their reporting-manager links, then the assignee links.
/// By default it runs on every startup and puts back what is missing, which suits the demo and the tests. With Seed:Mode set to
/// "Once" (a real deployment) it only fills a database without any users, so nothing an Admin changes later is ever undone.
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

    public const string ModeKey = "Seed:Mode";
    public const string OnceMode = "Once";

    /// <summary>The emails of the seed users, so a test reset can tell them from users made through the screens.</summary>
    public static IReadOnlyList<string> SeedEmails { get; } = SeedUsers.Select(seed => seed.Email).ToList();

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (string.Equals(configuration[ModeKey], OnceMode, StringComparison.OrdinalIgnoreCase))
        {
            await CreateFirstUsersAsync(cancellationToken);
            return;
        }

        await CreateUsersAsync();
        var usersByEmail = await ApplyReportingManagersAsync(SeedUsers, cancellationToken);
        await InsertAssigneeLinksAsync(email => usersByEmail[email], cancellationToken);
    }

    /// <summary>
    /// The first users of a real deployment, with their own email addresses. Only the Admin gets a password, and has to replace it at
    /// the first sign-in. The others have none: each chooses one with "Forgot your password?", so no password is ever shared.
    /// </summary>
    private async Task CreateFirstUsersAsync(CancellationToken cancellationToken)
    {
        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var addresses = RealAddresses();
        var people = SeedUsers
            .Select(seed => seed with { Email = addresses[seed.Email], ManagerEmail = addresses[seed.ManagerEmail] })
            .ToArray();

        if (!db.Database.IsRelational())
        {
            await CreateAllAsync();
            return;
        }

        // All or nothing: half a set of users would look like a finished one at the next start.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await CreateAllAsync();
            await transaction.CommitAsync(cancellationToken);
        });

        async Task CreateAllAsync()
        {
            foreach (var person in people)
            {
                var user = NewUser(person);
                user.MustChangePassword = true;

                var created = person.Role == Roles.Admin
                    ? await userManager.CreateAsync(user, PasswordFor(person.Role))
                    : await userManager.CreateAsync(user);
                EnsureSucceeded(created, $"create the first user {person.FullName}");
                EnsureSucceeded(await userManager.AddToRoleAsync(user, person.Role), $"add {person.FullName} to role {person.Role}");
            }

            var usersByEmail = await ApplyReportingManagersAsync(people, cancellationToken);
            await InsertAssigneeLinksAsync(email => usersByEmail[addresses[email]], cancellationToken);
            logger.LogInformation("Created the first {Count} users", people.Length);
        }
    }

    /// <summary>The real address of each seed user, from Seed:Emails:{first name}. Every problem is reported at once.</summary>
    private Dictionary<string, string> RealAddresses()
    {
        var addresses = new Dictionary<string, string>();
        var problems = new List<string>();
        foreach (var seed in SeedUsers)
        {
            var key = $"Seed:Emails:{seed.FullName.Split(' ')[0]}";
            var address = configuration[key]?.Trim();
            if (!MailAddress.TryCreate(address, out var parsed) || parsed.Address != address)
            {
                problems.Add($"{key} is not a valid email address");
            }
            else if (addresses.Values.Contains(address, StringComparer.OrdinalIgnoreCase))
            {
                problems.Add($"{key} is the same as the address of another user");
            }
            else
            {
                addresses[seed.Email] = address;
            }
        }

        return problems.Count == 0
            ? addresses
            : throw new InvalidOperationException($"The first users cannot be created: {string.Join("; ", problems)}.");
    }

    private ApplicationUser NewUser(SeedUser seed) => new()
    {
        UserName = seed.Email,
        Email = seed.Email,
        EmailConfirmed = true,
        FullName = seed.FullName,
        IsActive = true,
        IsAvailable = true,
        CreatedAt = clock.GetUtcNow(),
    };

    private async Task CreateUsersAsync()
    {
        foreach (var seed in SeedUsers)
        {
            if (await userManager.FindByEmailAsync(seed.Email) is not null)
            {
                continue;
            }

            var user = NewUser(seed);
            EnsureSucceeded(await userManager.CreateAsync(user, PasswordFor(seed.Role)), $"create seed user {seed.Email}");
            EnsureSucceeded(await userManager.AddToRoleAsync(user, seed.Role), $"add {seed.Email} to role {seed.Role}");

            logger.LogInformation("Created seed user {Email} in role {Role}", seed.Email, seed.Role);
        }
    }

    private async Task<Dictionary<string, ApplicationUser>> ApplyReportingManagersAsync(SeedUser[] people, CancellationToken cancellationToken)
    {
        var emails = people.Select(seed => seed.Email).ToArray();
        var usersByEmail = await db.Users
            .Where(user => emails.Contains(user.Email!))
            .ToDictionaryAsync(user => user.Email!, cancellationToken);

        foreach (var seed in people)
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

    private async Task InsertAssigneeLinksAsync(Func<string, ApplicationUser> userOf, CancellationToken cancellationToken)
    {
        var existing = await db.AssigneeSubCategories
            .Select(link => new { link.AssigneeId, link.SubCategoryId })
            .ToListAsync(cancellationToken);
        var known = existing.Select(link => (link.AssigneeId, link.SubCategoryId)).ToHashSet();

        foreach (var (subCategoryId, emails) in AssigneeLinks)
        {
            foreach (var email in emails)
            {
                var assigneeId = userOf(email).Id;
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
