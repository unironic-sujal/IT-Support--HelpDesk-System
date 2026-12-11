using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<SubCategoryDto>> GetSubCategoriesAsync(CancellationToken cancellationToken);
}

public sealed class CatalogService(AppDbContext db, ISettingsService settings) : ICatalogService
{
    public async Task<IReadOnlyList<SubCategoryDto>> GetSubCategoriesAsync(CancellationToken cancellationToken)
    {
        var subCategories = await db.SubCategories
            .AsNoTracking()
            .Where(subCategory => subCategory.IsActive)
            .OrderBy(subCategory => subCategory.SortOrder)
            .ToListAsync(cancellationToken);

        return subCategories
            .Select(subCategory => new SubCategoryDto(
                subCategory.Id,
                subCategory.Name,
                subCategory.Description,
                subCategory.DefaultPriority,
                subCategory.MinimumPriority,
                settings.GetSlaTargetMinutes(subCategory.DefaultPriority),
                subCategory.RequiresApproval,
                subCategory.AssetTagRule,
                subCategory.DeviceTypeRule,
                subCategory.RequiresTargetSystem,
                subCategory.RequiresVpnDetails))
            .ToList();
    }
}
