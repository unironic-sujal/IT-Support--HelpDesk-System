using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IRoutingService
{
    Task<RoutingDto> GetAsync(CancellationToken cancellationToken);

    /// <summary>Saves availability and sub-category links in one step, then returns the screen as it now stands.</summary>
    Task<RoutingDto> SaveAsync(SaveRoutingDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// Which Assignee handles which sub-category and who is available (US-8.2). An Assignee receives automatic
/// assignments only while their account is active and they are marked available; either way they keep the requests
/// they already have (AC3).
/// </summary>
public sealed class RoutingService(AppDbContext db, TimeProvider clock) : IRoutingService
{
    public async Task<RoutingDto> GetAsync(CancellationToken cancellationToken)
    {
        var assignees = await db.Users
            .AsNoTracking()
            .Where(IsAssignee)
            .OrderBy(user => user.FullName)
            .Select(user => new
            {
                user.Id,
                user.FullName,
                Email = user.Email ?? string.Empty,
                user.Department,
                user.IsActive,
                user.IsAvailable,
                user.LastAssignedAt,
                Open = db.Requests.Count(item => item.AssigneeId == user.Id && item.Status != RequestStatus.Resolved),
            })
            .ToListAsync(cancellationToken);

        var links = await db.AssigneeSubCategories
            .AsNoTracking()
            .Select(link => new { link.AssigneeId, link.SubCategoryId })
            .ToListAsync(cancellationToken);

        var subCategories = await db.SubCategories
            .AsNoTracking()
            .Where(item => item.IsActive)
            .OrderBy(item => item.Id)
            .Select(item => new RoutingSubCategoryDto(item.Id, item.Name, item.RequiresApproval))
            .ToListAsync(cancellationToken);

        var shown = subCategories.Select(item => item.Id).ToHashSet();
        var rows = assignees
            .Select(user => new RoutingAssigneeDto(
                user.Id,
                user.FullName,
                user.Email,
                user.Department,
                user.IsActive,
                user.IsAvailable,
                user.Open,
                user.LastAssignedAt,
                links.Where(link => link.AssigneeId == user.Id && shown.Contains(link.SubCategoryId)).Select(link => link.SubCategoryId).Order().ToList()))
            .ToList();

        return new RoutingDto(rows, subCategories);
    }

    public async Task<RoutingDto> SaveAsync(SaveRoutingDto dto, CancellationToken cancellationToken)
    {
        var ids = dto.Assignees.Select(change => change.Id).ToList();
        if (ids.Distinct().Count() != ids.Count)
        {
            throw Invalid("assignees", "An Assignee can be listed only once.");
        }

        var users = await db.Users.Where(IsAssignee).Where(user => ids.Contains(user.Id)).ToListAsync(cancellationToken);
        var unknown = ids.Except(users.Select(user => user.Id)).ToList();
        if (unknown.Count > 0)
        {
            throw Invalid("assignees", "One of the people listed is not an Assignee.");
        }

        var validSubCategories = await db.SubCategories.Where(item => item.IsActive).Select(item => item.Id).ToListAsync(cancellationToken);
        var requested = dto.Assignees.SelectMany(change => change.SubCategoryIds ?? []).Distinct().ToList();
        if (requested.Except(validSubCategories).Any())
        {
            throw Invalid("assignees", "One of the sub-categories does not exist.");
        }

        var existing = await db.AssigneeSubCategories.Where(link => ids.Contains(link.AssigneeId)).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();

        foreach (var change in dto.Assignees)
        {
            var user = users.Single(item => item.Id == change.Id);
            if (change.IsAvailable is { } isAvailable && user.IsAvailable != isAvailable)
            {
                user.IsAvailable = isAvailable;
                user.UpdatedAt = now;
            }

            if (change.SubCategoryIds is null)
            {
                continue;
            }

            // The screen does not show inactive sub-categories, so their links are kept for the day one is switched on again.
            var wanted = change.SubCategoryIds.ToHashSet();
            var current = existing.Where(link => link.AssigneeId == change.Id && validSubCategories.Contains(link.SubCategoryId)).ToList();

            db.AssigneeSubCategories.RemoveRange(current.Where(link => !wanted.Contains(link.SubCategoryId)));
            foreach (var subCategoryId in wanted.Except(current.Select(link => link.SubCategoryId)))
            {
                db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = change.Id, SubCategoryId = subCategoryId, CreatedAt = now });
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsSaveConflict())
        {
            throw new ConflictException("The routing was changed by someone else. Reload the page and try again.");
        }

        return await GetAsync(cancellationToken);
    }

    private System.Linq.Expressions.Expression<Func<ApplicationUser, bool>> IsAssignee =>
        user => db.UserRoles.Any(userRole => userRole.UserId == user.Id
            && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Assignee));

    private static ValidationException Invalid(string field, string message) => new([new ValidationFailure(field, message)]);
}
