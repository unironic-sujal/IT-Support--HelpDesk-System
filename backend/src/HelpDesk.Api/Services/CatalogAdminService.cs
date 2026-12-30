using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ICatalogAdminService
{
    Task<CategoryDto> GetCategoryAsync(CancellationToken cancellationToken);

    Task<CategoryDto> UpdateCategoryAsync(int actorId, UpdateCategoryDto dto, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminSubCategoryDto>> ListSubCategoriesAsync(CancellationToken cancellationToken);

    Task<AdminSubCategoryDto> CreateSubCategoryAsync(int actorId, SaveSubCategoryDto dto, CancellationToken cancellationToken);

    Task<AdminSubCategoryDto> UpdateSubCategoryAsync(int actorId, int id, SaveSubCategoryDto dto, CancellationToken cancellationToken);

    /// <summary>Removes a sub-category nobody used, or deactivates one that requests still use (US-3.2 AC2).</summary>
    Task<DeleteSubCategoryResultDto> DeleteSubCategoryAsync(int actorId, int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogAuditEntryDto>> GetAuditAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Catalogue management for Admins (US-3.2, US-3.3). Requests keep their own priority and SLA, so a changed default only
/// reaches new requests, and a sub-category that requests use is deactivated, never deleted. Every change is audited.
/// </summary>
public sealed class CatalogAdminService(
    AppDbContext db,
    ISettingsService settings,
    TimeProvider clock,
    ILogger<CatalogAdminService> logger) : ICatalogAdminService
{
    public async Task<CategoryDto> GetCategoryAsync(CancellationToken cancellationToken)
    {
        var category = await db.Categories.AsNoTracking().OrderBy(item => item.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("The category was not found.");
        return await ToDtoAsync(category, cancellationToken);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(int actorId, UpdateCategoryDto dto, CancellationToken cancellationToken)
    {
        var category = await db.Categories.OrderBy(item => item.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("The category was not found.");

        var name = dto.Name.Trim();
        var description = dto.Description.Trim();

        if (await db.Categories.AnyAsync(item => item.Id != category.Id && item.Name.ToLower() == name.ToLower(), cancellationToken))
        {
            throw new ConflictException("Another category already has this name.", "name");
        }

        var deactivating = category.IsActive && !dto.IsActive;
        if (deactivating)
        {
            var active = await db.SubCategories.CountAsync(item => item.CategoryId == category.Id && item.IsActive, cancellationToken);
            if (active > 0)
            {
                throw new ConflictException(
                    $"{category.Name} still has {active} active {(active == 1 ? "sub-category" : "sub-categories")}. Deactivate {(active == 1 ? "it" : "them")} first, then deactivate the category.",
                    "isActive");
            }
        }

        var changes = new List<string>();
        Track(changes, "name", category.Name, name);
        Track(changes, "description", category.Description, description);

        var activating = !category.IsActive && dto.IsActive;
        category.Name = name;
        category.Description = description;
        category.IsActive = dto.IsActive;

        if (changes.Count > 0)
        {
            category.UpdatedAt = clock.GetUtcNow();
            Audit(actorId, AuditActions.CategoryUpdated, AuditActions.CategorySubject, category.Id, $"{name}: changed {string.Join("; ", changes)}");
        }

        if (deactivating)
        {
            category.UpdatedAt = clock.GetUtcNow();
            Audit(actorId, AuditActions.CategoryDeactivated, AuditActions.CategorySubject, category.Id, $"{name} was deactivated.");
        }
        else if (activating)
        {
            category.UpdatedAt = clock.GetUtcNow();
            Audit(actorId, AuditActions.CategoryReactivated, AuditActions.CategorySubject, category.Id, $"{name} was activated again.");
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Admin {ActorId} updated category {CategoryId}", actorId, category.Id);
        return await ToDtoAsync(category, cancellationToken);
    }

    public async Task<IReadOnlyList<AdminSubCategoryDto>> ListSubCategoriesAsync(CancellationToken cancellationToken)
    {
        var subCategories = await db.SubCategories.AsNoTracking()
            .OrderBy(item => item.SortOrder).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var counts = await CountRequestsAsync(null, cancellationToken);
        return subCategories.Select(item => ToDto(item, counts)).ToList();
    }

    public async Task<AdminSubCategoryDto> CreateSubCategoryAsync(int actorId, SaveSubCategoryDto dto, CancellationToken cancellationToken)
    {
        var category = await db.Categories.OrderBy(item => item.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("The category was not found.");
        var name = dto.Name.Trim();

        await EnsureNameFreeAsync(name, null, cancellationToken);
        if (dto.IsActive)
        {
            EnsureCategoryActive(category);
        }

        var now = clock.GetUtcNow();
        var nextOrder = (await db.SubCategories.MaxAsync(item => (int?)item.SortOrder, cancellationToken) ?? 0) + 1;
        var subCategory = new SubCategory
        {
            CategoryId = category.Id,
            SortOrder = nextOrder,
            CreatedAt = now,
        };
        Apply(subCategory, dto, name);
        db.SubCategories.Add(subCategory);
        await SaveNameAsync(cancellationToken);

        Audit(actorId, AuditActions.SubCategoryCreated, AuditActions.SubCategorySubject, subCategory.Id,
            $"{name}: created with {subCategory.DefaultPriority} default priority{(dto.IsActive ? string.Empty : ", inactive")}.");
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} created sub-category {SubCategoryId}", actorId, subCategory.Id);
        return await LoadAsync(subCategory.Id, cancellationToken);
    }

    public async Task<AdminSubCategoryDto> UpdateSubCategoryAsync(int actorId, int id, SaveSubCategoryDto dto, CancellationToken cancellationToken)
    {
        var subCategory = await db.SubCategories.Include(item => item.Category).FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("That sub-category was not found.");
        var name = dto.Name.Trim();

        await EnsureNameFreeAsync(name, id, cancellationToken);
        var activating = !subCategory.IsActive && dto.IsActive;
        if (activating)
        {
            EnsureCategoryActive(subCategory.Category!);
        }

        var changes = new List<string>();
        Track(changes, "name", subCategory.Name, name);
        Track(changes, "description", subCategory.Description, dto.Description.Trim());
        Track(changes, "default priority", subCategory.DefaultPriority.ToString(), dto.DefaultPriority.ToString());
        Track(changes, "minimum priority", subCategory.MinimumPriority.ToString(), dto.MinimumPriority.ToString());
        Track(changes, "approval", YesNo(subCategory.RequiresApproval), YesNo(dto.RequiresApproval));
        Track(changes, "asset tag", subCategory.AssetTagRule.ToString(), dto.AssetTagRule.ToString());
        Track(changes, "device type", subCategory.DeviceTypeRule.ToString(), dto.DeviceTypeRule.ToString());
        Track(changes, "target system", YesNo(subCategory.RequiresTargetSystem), YesNo(dto.RequiresTargetSystem));
        Track(changes, "VPN details", YesNo(subCategory.RequiresVpnDetails), YesNo(dto.RequiresVpnDetails));
        Track(changes, "outage", YesNo(subCategory.IsOutage), YesNo(dto.IsOutage));

        var deactivating = subCategory.IsActive && !dto.IsActive;
        var previousName = subCategory.Name;
        Apply(subCategory, dto, name);

        var now = clock.GetUtcNow();
        if (changes.Count > 0)
        {
            subCategory.UpdatedAt = now;
            Audit(actorId, AuditActions.SubCategoryUpdated, AuditActions.SubCategorySubject, subCategory.Id, $"{previousName}: changed {string.Join("; ", changes)}");
        }

        if (deactivating)
        {
            subCategory.UpdatedAt = now;
            Audit(actorId, AuditActions.SubCategoryDeactivated, AuditActions.SubCategorySubject, subCategory.Id, $"{name} was deactivated.");
        }
        else if (activating)
        {
            subCategory.UpdatedAt = now;
            Audit(actorId, AuditActions.SubCategoryReactivated, AuditActions.SubCategorySubject, subCategory.Id, $"{name} was activated again.");
        }

        await SaveNameAsync(cancellationToken);
        logger.LogInformation("Admin {ActorId} updated sub-category {SubCategoryId}", actorId, subCategory.Id);
        return await LoadAsync(subCategory.Id, cancellationToken);
    }

    public async Task<DeleteSubCategoryResultDto> DeleteSubCategoryAsync(int actorId, int id, CancellationToken cancellationToken)
    {
        var subCategory = await db.SubCategories.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("That sub-category was not found.");

        var used = await db.Requests.AnyAsync(request => request.SubCategoryId == id, cancellationToken);
        if (used)
        {
            if (subCategory.IsActive)
            {
                subCategory.IsActive = false;
                subCategory.UpdatedAt = clock.GetUtcNow();
                Audit(actorId, AuditActions.SubCategoryDeactivated, AuditActions.SubCategorySubject, id,
                    $"{subCategory.Name} was deactivated instead of deleted, because requests use it.");
                await db.SaveChangesAsync(cancellationToken);
            }

            logger.LogInformation("Admin {ActorId} deleted sub-category {SubCategoryId}: kept as inactive", actorId, id);
            return new DeleteSubCategoryResultDto("Deactivated", await LoadAsync(id, cancellationToken));
        }

        db.AssigneeSubCategories.RemoveRange(await db.AssigneeSubCategories.Where(link => link.SubCategoryId == id).ToListAsync(cancellationToken));
        db.SubCategories.Remove(subCategory);
        Audit(actorId, AuditActions.SubCategoryDeleted, AuditActions.SubCategorySubject, id, $"{subCategory.Name} was deleted. No request used it.");
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {ActorId} deleted sub-category {SubCategoryId}", actorId, id);
        return new DeleteSubCategoryResultDto("Deleted", null);
    }

    public async Task<IReadOnlyList<CatalogAuditEntryDto>> GetAuditAsync(CancellationToken cancellationToken) =>
        await db.AuditEntries
            .AsNoTracking()
            .Where(entry => entry.SubjectType != null)
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Take(30)
            .Select(entry => new CatalogAuditEntryDto(
                entry.Id,
                entry.Action,
                entry.Actor != null ? entry.Actor.FullName : null,
                entry.SubjectType,
                entry.Detail,
                entry.CreatedAt))
            .ToListAsync(cancellationToken);

    private static void Apply(SubCategory subCategory, SaveSubCategoryDto dto, string name)
    {
        subCategory.Name = name;
        subCategory.Description = dto.Description.Trim();
        subCategory.DefaultPriority = dto.DefaultPriority;
        subCategory.MinimumPriority = dto.MinimumPriority;
        subCategory.RequiresApproval = dto.RequiresApproval;
        subCategory.AssetTagRule = dto.AssetTagRule;
        subCategory.DeviceTypeRule = dto.DeviceTypeRule;
        subCategory.RequiresTargetSystem = dto.RequiresTargetSystem;
        subCategory.RequiresVpnDetails = dto.RequiresVpnDetails;
        subCategory.IsOutage = dto.IsOutage;
        subCategory.IsActive = dto.IsActive;
    }

    private async Task EnsureNameFreeAsync(string name, int? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.ToLower();
        if (await db.SubCategories.AnyAsync(item => item.Id != exceptId && item.Name.ToLower() == lower, cancellationToken))
        {
            throw NameTaken();
        }
    }

    /// <summary>The name was free when it was checked, but another Admin may have saved it since.</summary>
    private async Task SaveNameAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            throw NameTaken();
        }
    }

    private static ConflictException NameTaken() => new("Another sub-category already has this name.", "name");

    private static void EnsureCategoryActive(Category category)
    {
        if (!category.IsActive)
        {
            throw new ConflictException($"{category.Name} is inactive. Activate the category before activating its sub-categories.", "isActive");
        }
    }

    private async Task<AdminSubCategoryDto> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var subCategory = await db.SubCategories.AsNoTracking().FirstAsync(item => item.Id == id, cancellationToken);
        var counts = await CountRequestsAsync(id, cancellationToken);
        return ToDto(subCategory, counts);
    }

    private async Task<Dictionary<int, (int Total, int Open)>> CountRequestsAsync(int? subCategoryId, CancellationToken cancellationToken)
    {
        var rows = await db.Requests.AsNoTracking()
            .Where(request => subCategoryId == null || request.SubCategoryId == subCategoryId)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new
            {
                group.Key,
                Total = group.Count(),
                Open = group.Count(request => request.Status != RequestStatus.Resolved),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Key, row => (row.Total, row.Open));
    }

    private AdminSubCategoryDto ToDto(SubCategory item, Dictionary<int, (int Total, int Open)> counts)
    {
        counts.TryGetValue(item.Id, out var count);
        return new AdminSubCategoryDto(
            item.Id,
            item.Name,
            item.Description,
            item.DefaultPriority,
            item.MinimumPriority,
            settings.GetSlaTargetMinutes(item.DefaultPriority),
            item.RequiresApproval,
            item.AssetTagRule,
            item.DeviceTypeRule,
            item.RequiresTargetSystem,
            item.RequiresVpnDetails,
            item.IsOutage,
            item.IsActive,
            item.SortOrder,
            count.Total,
            count.Open);
    }

    private async Task<CategoryDto> ToDtoAsync(Category category, CancellationToken cancellationToken)
    {
        var total = await db.SubCategories.CountAsync(item => item.CategoryId == category.Id, cancellationToken);
        var active = await db.SubCategories.CountAsync(item => item.CategoryId == category.Id && item.IsActive, cancellationToken);
        return new CategoryDto(category.Id, category.Name, category.Description, category.IsActive, total, active, category.UpdatedAt);
    }

    private void Audit(int actorId, string action, string subjectType, int subjectId, string? detail) =>
        db.AuditEntries.Add(new AuditEntry
        {
            ActorId = actorId,
            Action = action,
            SubjectType = subjectType,
            SubjectId = subjectId,
            Detail = detail is { Length: > 500 } ? detail[..497] + "..." : detail,
            CreatedAt = clock.GetUtcNow(),
        });

    private static void Track(List<string> changes, string label, string before, string after)
    {
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            changes.Add($"{label} {Show(before)} to {Show(after)}");
        }
    }

    private static string Show(string value) => string.IsNullOrEmpty(value) ? "none" : value.Length > 60 ? value[..57] + "..." : value;

    private static string YesNo(bool value) => value ? "yes" : "no";
}
