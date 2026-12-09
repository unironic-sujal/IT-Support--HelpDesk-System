using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<SubCategoryDto>> GetSubCategoriesAsync(CancellationToken cancellationToken);
}

public sealed class CatalogService(AppDbContext db) : ICatalogService
{
    public async Task<IReadOnlyList<SubCategoryDto>> GetSubCategoriesAsync(CancellationToken cancellationToken) =>
        await db.SubCategories
            .AsNoTracking()
            .Where(subCategory => subCategory.IsActive)
            .OrderBy(subCategory => subCategory.SortOrder)
            .Select(subCategory => new SubCategoryDto(
                subCategory.Id,
                subCategory.Name,
                subCategory.Description,
                subCategory.DefaultPriority,
                subCategory.RequiresApproval,
                subCategory.AssetTagRule,
                subCategory.DeviceTypeRule,
                subCategory.RequiresTargetSystem,
                subCategory.RequiresVpnDetails))
            .ToListAsync(cancellationToken);
}
