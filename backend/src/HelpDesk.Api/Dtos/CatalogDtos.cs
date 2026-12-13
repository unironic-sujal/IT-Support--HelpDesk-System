using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

public sealed record SubCategoryDto(
    int Id,
    string Name,
    string Description,
    Priority DefaultPriority,
    Priority MinimumPriority,
    int SlaTargetMinutes,
    bool RequiresApproval,
    FieldRule AssetTagRule,
    FieldRule DeviceTypeRule,
    bool RequiresTargetSystem,
    bool RequiresVpnDetails);

/// <summary>A sub-category as a list filter offers it. Deactivated ones stay so requests that use them can still be found.</summary>
public sealed record SubCategoryFilterOptionDto(int Id, string Name, bool IsActive);

/// <summary>The category shown to Requesters on the new request page (US-3.3 AC1).</summary>
public sealed record CategoryInfoDto(string Name, string Description);

/// <summary>The category as the Admin manages it (US-3.3).</summary>
public sealed record CategoryDto(
    int Id,
    string Name,
    string Description,
    bool IsActive,
    int SubCategoryCount,
    int ActiveSubCategoryCount,
    DateTimeOffset? UpdatedAt);

public sealed record UpdateCategoryDto(string Name, string Description, bool IsActive);

/// <summary>A sub-category as the Admin sees it, active or not, with how many requests use it (US-3.2).</summary>
public sealed record AdminSubCategoryDto(
    int Id,
    string Name,
    string Description,
    Priority DefaultPriority,
    Priority MinimumPriority,
    int SlaTargetMinutes,
    bool RequiresApproval,
    FieldRule AssetTagRule,
    FieldRule DeviceTypeRule,
    bool RequiresTargetSystem,
    bool RequiresVpnDetails,
    bool IsOutage,
    bool IsActive,
    int SortOrder,
    int RequestCount,
    int OpenRequestCount);

public sealed record SaveSubCategoryDto(
    string Name,
    string Description,
    Priority DefaultPriority,
    Priority MinimumPriority,
    bool RequiresApproval,
    FieldRule AssetTagRule,
    FieldRule DeviceTypeRule,
    bool RequiresTargetSystem,
    bool RequiresVpnDetails,
    bool IsOutage,
    bool IsActive = true);

/// <summary>What a delete did: removed for good, or deactivated because requests still use it (US-3.2 AC2).</summary>
public sealed record DeleteSubCategoryResultDto(string Outcome, AdminSubCategoryDto? SubCategory);

/// <summary>One line of the catalogue change log.</summary>
public sealed record CatalogAuditEntryDto(long Id, string Action, string? ActorName, string? Subject, string? Detail, DateTimeOffset CreatedAt);
