using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Services;

public interface ISystemInfoService
{
    Task<SystemInfoDto> GetInfoAsync(CancellationToken cancellationToken);
}

public sealed class SystemInfoService(TimeProvider clock, IHostEnvironment environment, IConfiguration configuration)
    : ISystemInfoService
{
    public Task<SystemInfoDto> GetInfoAsync(CancellationToken cancellationToken)
    {
        var info = new SystemInfoDto(
            "HelpDesk IT Support API",
            configuration["Build:Number"] ?? "local",
            environment.EnvironmentName,
            clock.GetUtcNow());

        return Task.FromResult(info);
    }
}
