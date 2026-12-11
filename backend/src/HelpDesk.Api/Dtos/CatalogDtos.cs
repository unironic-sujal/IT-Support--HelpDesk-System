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
