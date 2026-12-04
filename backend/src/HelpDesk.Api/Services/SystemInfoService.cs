using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ISystemInfoService
{
    Task<SystemInfoDto> GetInfoAsync(CancellationToken cancellationToken);
}

public sealed class SystemInfoService(
    AppDbContext db,
    TimeProvider clock,
    IHostEnvironment environment,
    IConfiguration configuration) : ISystemInfoService
{
    public async Task<SystemInfoDto> GetInfoAsync(CancellationToken cancellationToken)
    {
        var subCategoryCount = await db.SubCategories.CountAsync(cancellationToken);

        return new SystemInfoDto(
            "HelpDesk IT Support API",
            configuration["Build:Number"] ?? "local",
            environment.EnvironmentName,
            clock.GetUtcNow(),
            subCategoryCount);
    }
}
