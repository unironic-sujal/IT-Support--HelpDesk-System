using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services;

public interface IUserAdminService
{
    Task<PagedResult<UserDto>> ListAsync(UserListQuery query, CancellationToken cancellationToken);

    Task<UserSummaryDto> GetSummaryAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<UserOptionDto>> GetOptionsAsync(CancellationToken cancellationToken);

    Task<UserDto> GetAsync(int id, CancellationToken cancellationToken);

    Task<UserDto> CreateAsync(int actorId, CreateUserDto dto, CancellationToken cancellationToken);

    Task<UserDto> UpdateAsync(int actorId, int id, UpdateUserDto dto, CancellationToken cancellationToken);

    /// <summary>Lets a locked account sign in at once and clears its failed-login count (US-2.3 AC1).</summary>
    Task<UserDto> UnlockAsync(int actorId, int id, CancellationToken cancellationToken);

    /// <summary>Sets a new temporary password and unlocks the account (US-2.3 AC1, AC2).</summary>
    Task<UserDto> SetPasswordAsync(int actorId, int id, SetPasswordDto dto, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditEntryDto>> GetAuditAsync(int id, CancellationToken cancellationToken);
}

/// <summary>
/// User management for Admins (US-2.1 to US-2.3). People are never hard-deleted: a deactivated account cannot sign
/// in, but its requests, comments and history stay. Every change is written to the audit trail with the Admin's id.
/// </summary>
public sealed class UserAdminService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    IOptions<IdentityOptions> identityOptions,
    TimeProvider clock,
    ILogger<UserAdminService> logger) : IUserAdminService
{
    // An object initializer, not a constructor: EF can then translate filters that are written against the projection.
    private sealed class Row
    {
        public int Id { get; init; }

        public string FullName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;

        public string Role { get; init; } = string.Empty;

        public string? Department { get; init; }

        public bool IsActive { get; init; }

        public bool IsAvailable { get; init; }

        public int? ReportingManagerId { get; init; }

        public string? ReportingManagerName { get; init; }

        public bool LockoutEnabled { get; init; }

        public DateTimeOffset? LockoutEnd { get; init; }

        public int FailedAttempts { get; init; }

        public bool MustChangePassword { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }

    public async Task<PagedResult<UserDto>> ListAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var rows = Rows();

        if (!string.IsNullOrEmpty(query.Role))
        {
            rows = rows.Where(row => row.Role == query.Role);
        }

        if (query.IsActive is { } active)
        {
            rows = rows.Where(row => row.IsActive == active);
        }

        if (query.IsLocked is { } locked)
        {
            rows = locked
                ? rows.Where(row => row.LockoutEnabled && row.LockoutEnd > now)
                : rows.Where(row => !row.LockoutEnabled || row.LockoutEnd == null || row.LockoutEnd <= now);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            rows = rows.Where(row => row.FullName.Contains(text) || row.Email.Contains(text) || (row.Department != null && row.Department.Contains(text)));
        }

        var total = await rows.CountAsync(cancellationToken);
        var page = await rows
            .OrderBy(row => row.FullName)
            .ThenBy(row => row.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<UserDto>(page.Select(row => ToDto(row, now)).ToList(), query.Page, query.PageSize, total);
    }

    public async Task<UserSummaryDto> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var groups = await Rows()
            .GroupBy(row => new { row.Role, row.IsActive, Locked = row.LockoutEnabled && row.LockoutEnd > now })
            .Select(group => new { group.Key.Role, group.Key.IsActive, group.Key.Locked, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return new UserSummaryDto(
            groups.Sum(group => group.Count),
            groups.Where(group => group.IsActive).Sum(group => group.Count),
            groups.Where(group => !group.IsActive).Sum(group => group.Count),
            groups.Where(group => group.Locked && group.IsActive).Sum(group => group.Count),
            groups.Where(group => group.Role == Roles.Admin).Sum(group => group.Count),
            groups.Where(group => group.Role == Roles.Assignee).Sum(group => group.Count),
            groups.Where(group => group.Role == Roles.Requester).Sum(group => group.Count));
    }

    public async Task<IReadOnlyList<UserOptionDto>> GetOptionsAsync(CancellationToken cancellationToken) =>
        await Rows()
            .Where(row => row.IsActive)
            .OrderBy(row => row.FullName)
            .Select(row => new UserOptionDto(row.Id, row.FullName, row.Email, row.Role))
            .ToListAsync(cancellationToken);

    public async Task<UserDto> GetAsync(int id, CancellationToken cancellationToken) => await LoadAsync(id, cancellationToken);

    public async Task<UserDto> CreateAsync(int actorId, CreateUserDto dto, CancellationToken cancellationToken)
    {
        var email = dto.Email.Trim();
        await EnsureEmailFreeAsync(email, null);
        await EnsureManagerAsync(dto.ReportingManagerId, null, cancellationToken);

        var now = clock.GetUtcNow();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = dto.FullName.Trim(),
            Department = Clean(dto.Department),
            IsActive = dto.IsActive,
            IsAvailable = true,
            ReportingManagerId = dto.ReportingManagerId,
            LockoutEnabled = true,

            // The password an Admin types for someone else is only a first one: the person chooses their own when they sign in.
            MustChangePassword = true,
            CreatedAt = now,
        };

        Succeeded(await SaveEmailAsync(() => users.CreateAsync(user, dto.Password)), "password");
        Succeeded(await users.AddToRoleAsync(user, dto.Role), "role");

        Audit(actorId, AuditActions.UserCreated, user.Id, $"Created as {dto.Role}{(dto.IsActive ? string.Empty : " (inactive)")}.");
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} created user {UserId} as {Role}", actorId, user.Id, dto.Role);
        return await LoadAsync(user.Id, cancellationToken);
    }

    public async Task<UserDto> UpdateAsync(int actorId, int id, UpdateUserDto dto, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);
        var oldRole = await RoleOfAsync(user);
        var email = dto.Email.Trim();
        var emailChanged = !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase);
        var roleChanged = oldRole != dto.Role;
        var deactivating = user.IsActive && !dto.IsActive;
        var reactivating = !user.IsActive && dto.IsActive;

        if (emailChanged)
        {
            await EnsureEmailFreeAsync(email, user.Id);
        }

        if (dto.ReportingManagerId != user.ReportingManagerId)
        {
            await EnsureManagerAsync(dto.ReportingManagerId, user.Id, cancellationToken);
        }

        if (user.Id == actorId && (deactivating || roleChanged))
        {
            throw new ConflictException(deactivating ? "You cannot deactivate your own account." : "You cannot change your own role.");
        }

        if ((deactivating || roleChanged) && oldRole == Roles.Admin)
        {
            await EnsureAnotherAdminAsync(user.Id, cancellationToken);
        }

        if (deactivating || roleChanged)
        {
            await EnsureNothingStrandedAsync(user, deactivating ? "deactivate" : "change the role of", cancellationToken);
        }

        var changes = new List<string>();
        Track(changes, "name", user.FullName, dto.FullName.Trim());
        Track(changes, "email", user.Email, email);
        Track(changes, "department", user.Department, Clean(dto.Department));
        Track(changes, "role", oldRole, dto.Role);
        if (user.ReportingManagerId != dto.ReportingManagerId)
        {
            changes.Add($"reporting manager {await NameOfAsync(user.ReportingManagerId, cancellationToken)} to {await NameOfAsync(dto.ReportingManagerId, cancellationToken)}");
        }

        user.FullName = dto.FullName.Trim();
        user.Email = email;
        user.UserName = email;
        user.Department = Clean(dto.Department);
        user.ReportingManagerId = dto.ReportingManagerId;
        user.IsActive = dto.IsActive;
        user.UpdatedAt = clock.GetUtcNow();

        await users.UpdateNormalizedEmailAsync(user);
        await users.UpdateNormalizedUserNameAsync(user);
        Succeeded(await SaveEmailAsync(() => users.UpdateAsync(user)), "email");

        if (roleChanged)
        {
            Succeeded(await users.RemoveFromRoleAsync(user, oldRole), "role");
            Succeeded(await users.AddToRoleAsync(user, dto.Role), "role");
        }

        if (changes.Count > 0)
        {
            Audit(actorId, AuditActions.UserUpdated, user.Id, $"Changed {string.Join("; ", changes)}.");
        }

        if (deactivating)
        {
            Audit(actorId, AuditActions.UserDeactivated, user.Id, null);
        }
        else if (reactivating)
        {
            Audit(actorId, AuditActions.UserReactivated, user.Id, null);
        }

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} updated user {UserId}", actorId, user.Id);
        return await LoadAsync(user.Id, cancellationToken);
    }

    public async Task<UserDto> UnlockAsync(int actorId, int id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);
        await ClearLockoutAsync(user);

        Audit(actorId, AuditActions.UserUnlocked, user.Id, null);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} unlocked user {UserId}", actorId, user.Id);
        return await LoadAsync(user.Id, cancellationToken);
    }

    public async Task<UserDto> SetPasswordAsync(int actorId, int id, SetPasswordDto dto, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);

        foreach (var validator in users.PasswordValidators)
        {
            Succeeded(await validator.ValidateAsync(users, user, dto.NewPassword), "newPassword");
        }

        user.PasswordHash = users.PasswordHasher.HashPassword(user, dto.NewPassword);
        user.MustChangePassword = true;
        user.UpdatedAt = clock.GetUtcNow();
        Succeeded(await users.UpdateAsync(user), "newPassword");
        Succeeded(await users.UpdateSecurityStampAsync(user), "newPassword");
        await ClearLockoutAsync(user);

        // The password itself is never written anywhere: only the fact that it was set.
        Audit(actorId, AuditActions.PasswordSet, user.Id, "A new temporary password was set and the account unlocked. The person must choose their own at the next sign-in.");
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} set a new password for user {UserId}", actorId, user.Id);
        return await LoadAsync(user.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<AuditEntryDto>> GetAuditAsync(int id, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(user => user.Id == id, cancellationToken))
        {
            throw new NotFoundException("That user was not found.");
        }

        return await db.AuditEntries
            .AsNoTracking()
            .Where(entry => entry.TargetUserId == id)
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Take(25)
            .Select(entry => new AuditEntryDto(entry.Id, entry.Action, entry.Actor != null ? entry.Actor.FullName : null, entry.Detail, entry.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Row> Rows() =>
        from user in db.Users.AsNoTracking()
        join userRole in db.UserRoles on user.Id equals userRole.UserId
        join role in db.Roles on userRole.RoleId equals role.Id
        select new Row
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            Role = role.Name!,
            Department = user.Department,
            IsActive = user.IsActive,
            IsAvailable = user.IsAvailable,
            ReportingManagerId = user.ReportingManagerId,
            ReportingManagerName = user.ReportingManager != null ? user.ReportingManager.FullName : null,
            LockoutEnabled = user.LockoutEnabled,
            LockoutEnd = user.LockoutEnd,
            FailedAttempts = user.AccessFailedCount,
            MustChangePassword = user.MustChangePassword,
            CreatedAt = user.CreatedAt,
        };

    private async Task<UserDto> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var row = await Rows().FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("That user was not found.");

        return ToDto(row, clock.GetUtcNow());
    }

    private UserDto ToDto(Row row, DateTimeOffset now)
    {
        var locked = row.LockoutEnabled && row.LockoutEnd > now;
        var max = identityOptions.Value.Lockout.MaxFailedAccessAttempts;

        // Identity clears the counter at the moment it locks the account, so a locked account reports the full count.
        return new UserDto(
            row.Id,
            row.FullName,
            row.Email,
            row.Role,
            row.Department,
            row.IsActive,
            row.IsAvailable,
            row.ReportingManagerId,
            row.ReportingManagerName,
            locked,
            locked ? row.LockoutEnd : null,
            locked ? max : row.FailedAttempts,
            max,
            row.CreatedAt,
            row.MustChangePassword);
    }

    private async Task<ApplicationUser> FindAsync(int id) =>
        await users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            ?? throw new NotFoundException("That user was not found.");

    private async Task<string> RoleOfAsync(ApplicationUser user) =>
        (await users.GetRolesAsync(user)).FirstOrDefault() ?? throw new ConflictException("That account has no role.");

    private async Task ClearLockoutAsync(ApplicationUser user)
    {
        Succeeded(await users.SetLockoutEndDateAsync(user, null), "user");
        Succeeded(await users.ResetAccessFailedCountAsync(user), "user");
    }

    private async Task EnsureEmailFreeAsync(string email, int? ownId)
    {
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null && existing.Id != ownId)
        {
            throw EmailTaken();
        }
    }

    /// <summary>
    /// The address was free when it was checked, but another Admin may have saved it since. Identity notices that itself or the
    /// database refuses it, depending on how close the two were; the answer is the same.
    /// </summary>
    private static async Task<IdentityResult> SaveEmailAsync(Func<Task<IdentityResult>> save)
    {
        try
        {
            var result = await save();
            return result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName))
                ? throw EmailTaken()
                : result;
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            throw EmailTaken();
        }
    }

    private static ConflictException EmailTaken() => new("Another user already has this email address.", "email");

    /// <summary>A manager must be an active person other than the user, and the chain must not loop back to the user (US-2.2 AC1).</summary>
    private async Task EnsureManagerAsync(int? managerId, int? userId, CancellationToken cancellationToken)
    {
        if (managerId is null)
        {
            return;
        }

        if (managerId == userId)
        {
            throw Invalid("reportingManagerId", "A user cannot be their own reporting manager.");
        }

        var manager = await db.Users.AsNoTracking()
            .Where(user => user.Id == managerId)
            .Select(user => new { user.IsActive, user.ReportingManagerId })
            .FirstOrDefaultAsync(cancellationToken);

        if (manager is null || !manager.IsActive)
        {
            throw Invalid("reportingManagerId", "Choose an active user as the reporting manager.");
        }

        var next = manager.ReportingManagerId;
        for (var hops = 0; next is not null && userId is not null && hops < 50; hops++)
        {
            if (next == userId)
            {
                throw Invalid("reportingManagerId", "That would make a loop of reporting managers.");
            }

            next = await db.Users.AsNoTracking().Where(user => user.Id == next).Select(user => user.ReportingManagerId).FirstOrDefaultAsync(cancellationToken);
        }
    }

    private async Task EnsureAnotherAdminAsync(int userId, CancellationToken cancellationToken)
    {
        var others = await Rows().CountAsync(row => row.Role == Roles.Admin && row.IsActive && row.Id != userId, cancellationToken);
        if (others == 0)
        {
            throw new ConflictException("There must always be at least one active Admin.");
        }
    }

    /// <summary>Work that only this person can act on must be handed over first, so no request is left waiting for nobody.</summary>
    private async Task EnsureNothingStrandedAsync(ApplicationUser user, string verb, CancellationToken cancellationToken)
    {
        var open = await db.Requests.CountAsync(request => request.AssigneeId == user.Id && request.Status != RequestStatus.Resolved, cancellationToken);
        if (open > 0)
        {
            throw new ConflictException($"You cannot {verb} {user.FullName} yet: they still have {open} open {(open == 1 ? "request" : "requests")}. Reassign them first.");
        }

        var pending = await db.RequestApprovals.CountAsync(approval => approval.ApproverId == user.Id && approval.Decision == ApprovalDecision.Pending, cancellationToken);
        if (pending > 0)
        {
            throw new ConflictException($"You cannot {verb} {user.FullName} yet: {pending} {(pending == 1 ? "approval is" : "approvals are")} waiting for their decision.");
        }
    }

    private async Task<string> NameOfAsync(int? userId, CancellationToken cancellationToken) =>
        userId is null
            ? "none"
            : await db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.FullName).FirstOrDefaultAsync(cancellationToken) ?? "unknown";

    private void Audit(int actorId, string action, int targetId, string? detail) =>
        db.AuditEntries.Add(new AuditEntry
        {
            ActorId = actorId,
            Action = action,
            TargetUserId = targetId,
            Detail = detail,
            CreatedAt = clock.GetUtcNow(),
        });

    private static void Track(List<string> changes, string label, string? before, string? after)
    {
        if (!string.Equals(before ?? string.Empty, after ?? string.Empty, StringComparison.Ordinal))
        {
            changes.Add($"{label} {Show(before)} to {Show(after)}");
        }
    }

    private static string Show(string? value) => string.IsNullOrEmpty(value) ? "none" : value;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Succeeded(IdentityResult result, string field)
    {
        if (!result.Succeeded)
        {
            throw new ValidationException(result.Errors.Select(error => new ValidationFailure(field, error.Description)));
        }
    }

    private static ValidationException Invalid(string field, string message) => new([new ValidationFailure(field, message)]);
}
