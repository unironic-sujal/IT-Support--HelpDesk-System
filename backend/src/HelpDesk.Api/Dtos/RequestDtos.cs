using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

public sealed record CreateRequestDto(
    string Title,
    string Description,
    int SubCategoryId,
    string? AssetTag,
    DeviceType? DeviceType,
    string? TargetSystem);

public sealed record RequestListItemDto(
    int Id,
    string Reference,
    string Title,
    string SubCategory,
    Priority Priority,
    RequestStatus Status,
    string? AssigneeName,
    DateTimeOffset CreatedAt);

public sealed record RequestDetailDto(
    int Id,
    string Reference,
    string Title,
    string Description,
    string Category,
    string SubCategory,
    Priority Priority,
    RequestStatus Status,
    HoldReason? HoldReason,
    string RequesterName,
    string? AssigneeName,
    string? AssetTag,
    DeviceType? DeviceType,
    string? TargetSystem,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt);

public sealed record HistoryEntryDto(
    long Id,
    HistoryEventType EventType,
    string? OldValue,
    string? NewValue,
    string? Reason,
    string ActorName,
    DateTimeOffset CreatedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed class MyRequestsQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 10;
}
