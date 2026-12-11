using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IRequestService
{
    Task<RequestDetailDto> CreateAsync(int requesterId, CreateRequestDto dto, CancellationToken cancellationToken);

    Task<PagedResult<RequestListItemDto>> GetMineAsync(int requesterId, RequestListQuery query, CancellationToken cancellationToken);

    Task<MyRequestsSummaryDto> GetMineSummaryAsync(int requesterId, CancellationToken cancellationToken);

    Task<RequestDetailDto> GetByIdAsync(int userId, string role, int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<HistoryEntryDto>> GetHistoryAsync(int userId, string role, int id, CancellationToken cancellationToken);
}

public sealed class RequestService(AppDbContext db, ISettingsService settings, TimeProvider clock) : IRequestService
{
    public async Task<RequestDetailDto> CreateAsync(int requesterId, CreateRequestDto dto, CancellationToken cancellationToken)
    {
        var subCategory = await db.SubCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == dto.SubCategoryId && item.IsActive, cancellationToken)
            ?? throw new NotFoundException("Sub-category not found.");

        var now = clock.GetUtcNow();
        var request = new Request
        {
            Title = dto.Title.Trim(),
            Description = dto.Description.Trim(),
            SubCategoryId = subCategory.Id,
            RequesterId = requesterId,
            Priority = subCategory.DefaultPriority,
            Status = RequestStatus.New,
            AssetTag = subCategory.AssetTagRule == FieldRule.Hidden ? null : Clean(dto.AssetTag),
            DeviceType = subCategory.DeviceTypeRule == FieldRule.Hidden ? null : dto.DeviceType,
            TargetSystem = subCategory.RequiresTargetSystem ? Clean(dto.TargetSystem) : null,
            SlaTargetMinutes = settings.GetSlaTargetMinutes(subCategory.DefaultPriority),
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Requests.Add(request);
        db.RequestHistories.Add(new RequestHistory
        {
            Request = request,
            EventType = HistoryEventType.Created,
            NewValue = nameof(RequestStatus.New),
            ActorUserId = requesterId,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken);

        return await LoadDetailAsync(request.Id, cancellationToken);
    }

    public async Task<PagedResult<RequestListItemDto>> GetMineAsync(int requesterId, RequestListQuery query, CancellationToken cancellationToken)
    {
        var mine = db.Requests
            .AsNoTracking()
            .Where(request => request.RequesterId == requesterId)
            .ApplyFilters(query);
        var totalCount = await mine.CountAsync(cancellationToken);

        var items = await mine
            .ApplySort(query)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(request => new RequestListItemDto(
                request.Id,
                request.Reference,
                request.Title,
                request.SubCategory!.Name,
                request.Priority,
                request.Status,
                request.HoldReason,
                request.AssetTag,
                request.Assignee != null ? request.Assignee.FullName : null,
                request.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<RequestListItemDto>(items, query.Page, query.PageSize, totalCount);
    }

    public async Task<MyRequestsSummaryDto> GetMineSummaryAsync(int requesterId, CancellationToken cancellationToken)
    {
        var since = clock.GetUtcNow().AddDays(-30);

        var counts = await db.Requests
            .AsNoTracking()
            .Where(request => request.RequesterId == requesterId)
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Active = group.Count(request => request.Status != RequestStatus.Resolved),
                Waiting = group.Count(request => request.Status == RequestStatus.BlockedWaitingForApproval),
                Resolved = group.Count(request => request.Status == RequestStatus.Resolved && request.ResolvedAt >= since),
            })
            .FirstOrDefaultAsync(cancellationToken);

        return counts is null
            ? new MyRequestsSummaryDto(0, 0, 0)
            : new MyRequestsSummaryDto(counts.Active, counts.Waiting, counts.Resolved);
    }

    public async Task<RequestDetailDto> GetByIdAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        await EnsureAccessAsync(userId, role, id, cancellationToken);
        return await LoadDetailAsync(id, cancellationToken);
    }

    public async Task<IReadOnlyList<HistoryEntryDto>> GetHistoryAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        await EnsureAccessAsync(userId, role, id, cancellationToken);

        return await db.RequestHistories
            .AsNoTracking()
            .Where(history => history.RequestId == id)
            .OrderBy(history => history.CreatedAt)
            .ThenBy(history => history.Id)
            .Select(history => new HistoryEntryDto(
                history.Id,
                history.EventType,
                history.OldValue,
                history.NewValue,
                history.Reason,
                history.ActorUser != null ? history.ActorUser.FullName : "System",
                history.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task EnsureAccessAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        var owner = await db.Requests
            .AsNoTracking()
            .Where(request => request.Id == id)
            .Select(request => new { request.RequesterId, request.AssigneeId })
            .FirstOrDefaultAsync(cancellationToken);

        var allowed = owner is not null && role switch
        {
            Roles.Admin => true,
            Roles.Requester => owner.RequesterId == userId,
            Roles.Assignee => owner.AssigneeId == userId,
            _ => false,
        };

        if (!allowed)
        {
            throw new NotFoundException("Request not found.");
        }
    }

    private async Task<RequestDetailDto> LoadDetailAsync(int id, CancellationToken cancellationToken) =>
        await db.Requests
            .AsNoTracking()
            .Where(request => request.Id == id)
            .Select(request => new RequestDetailDto(
                request.Id,
                request.Reference,
                request.Title,
                request.Description,
                request.SubCategory!.Category!.Name,
                request.SubCategory!.Name,
                request.Priority,
                request.Status,
                request.HoldReason,
                request.Requester!.FullName,
                request.Assignee != null ? request.Assignee.FullName : null,
                request.AssetTag,
                request.DeviceType,
                request.TargetSystem,
                request.SlaTargetMinutes,
                request.CreatedAt,
                request.UpdatedAt,
                request.ResolvedAt))
            .FirstOrDefaultAsync(cancellationToken)
        ?? throw new NotFoundException("Request not found.");
}
