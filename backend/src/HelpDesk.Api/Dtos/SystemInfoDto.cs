namespace HelpDesk.Api.Dtos;

public sealed record SystemInfoDto(
    string Name,
    string BuildNumber,
    string Environment,
    DateTimeOffset UtcNow,
    int SubCategoryCount);
