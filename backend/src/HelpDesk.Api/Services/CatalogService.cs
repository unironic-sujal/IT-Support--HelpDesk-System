using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ICatalogService
{
    Task<IReadOnlyList<SubCategoryDto>> GetSubCategoriesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SubCategoryFilterOptionDto>> GetFilterOptionsAsync(CancellationToken cancellationToken);

    Task<CategoryInfoDto> GetCategoryAsync(CancellationToken cancellationToken);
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

    public async Task<IReadOnlyList<SubCategoryFilterOptionDto>> GetFilterOptionsAsync(CancellationToken cancellationToken) =>
        await db.SubCategories
            .AsNoTracking()
            .OrderBy(subCategory => subCategory.SortOrder)
            .Select(subCategory => new SubCategoryFilterOptionDto(subCategory.Id, subCategory.Name, subCategory.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<CategoryInfoDto> GetCategoryAsync(CancellationToken cancellationToken)
    {
        var category = await db.Categories
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => new CategoryInfoDto(item.Name, item.Description))
            .FirstOrDefaultAsync(cancellationToken);
        return category ?? throw new NotFoundException("The category was not found.");
    }
}
