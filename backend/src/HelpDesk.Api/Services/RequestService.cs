using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IRequestService
{
    Task<RequestDetailDto> CreateAsync(int requesterId, CreateRequestDto dto, CancellationToken cancellationToken);

    Task<PagedResult<RequestListItemDto>> GetMineAsync(int requesterId, MyRequestsQuery query, CancellationToken cancellationToken);

    Task<MyRequestsSummaryDto> GetMineSummaryAsync(int requesterId, CancellationToken cancellationToken);

    Task<PagedResult<AssignedRequestItemDto>> GetAssignedAsync(int assigneeId, AssignedRequestsQuery query, CancellationToken cancellationToken);

    Task<AssignedSummaryDto> GetAssignedSummaryAsync(int assigneeId, CancellationToken cancellationToken);

    Task<PagedResult<AllRequestItemDto>> GetAllAsync(AllRequestsQuery query, CancellationToken cancellationToken);

    Task<AllRequestsSummaryDto> GetAllSummaryAsync(CancellationToken cancellationToken);

    Task<RequestDetailDto> GetByIdAsync(int userId, string role, int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<HistoryEntryDto>> GetHistoryAsync(int userId, string role, int id, CancellationToken cancellationToken);
}

public sealed class RequestService(
    AppDbContext db,
    ISettingsService settings,
    IAssignmentService assignment,
    IApprovalService approvals,
    IAiAssistService aiAssist,
    TimeProvider clock,
    IRequestNotifier notifier) : IRequestService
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
            VpnStartDate = subCategory.RequiresVpnDetails ? dto.VpnStartDate : null,
            VpnDurationMonths = subCategory.RequiresVpnDetails ? (byte?)dto.VpnDurationMonths : null,
            VpnReason = subCategory.RequiresVpnDetails ? Clean(dto.VpnReason) : null,
            SlaTargetMinutes = settings.GetSlaTargetMinutes(subCategory.DefaultPriority),
            CreatedAt = now,
            UpdatedAt = now,
        };
        if (!subCategory.RequiresApproval)
        {
            SlaCalculator.Start(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));
        }

        db.Requests.Add(request);
        db.RequestHistories.Add(new RequestHistory
        {
            Request = request,
            EventType = HistoryEventType.Created,
            NewValue = nameof(RequestStatus.New),
            ActorUserId = requesterId,
            CreatedAt = now,
        });

        // A request that needs approval waits for a decision and is assigned after it (US-9.1, US-8.1 AC4).
        if (subCategory.RequiresApproval)
        {
            var approval = await approvals.StartAsync(request, now, cancellationToken);

            // The summary is made once and saved with the approval, so the email, the reminder and the screen all show the same text (US-11.2).
            // It is added only for the VPN reason and a failure leaves it empty: the approval goes ahead without it.
            if (subCategory.RequiresVpnDetails)
            {
                approval.AiSummary = await aiAssist.SummariseReasonAsync(request.VpnReason, subCategory.Name, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            await assignment.SaveWithAssignmentAsync(request, now, null, cancellationToken);
        }

        await notifier.RequestCreatedAsync(request.Id);
        return await LoadDetailAsync(requesterId, Roles.Requester, request.Id, cancellationToken);
    }

    public async Task<PagedResult<RequestListItemDto>> GetMineAsync(int requesterId, MyRequestsQuery query, CancellationToken cancellationToken)
    {
        var awaited = RequesterReplies.IsAwaited(db);
        var mine = db.Requests
            .AsNoTracking()
            .Where(request => request.RequesterId == requesterId)
            .ApplyFilters(query);
        if (query.Open)
        {
            mine = mine.Where(request => request.Status != RequestStatus.Resolved);
        }
        if (query.NeedsReply)
        {
            mine = mine.Where(awaited);
        }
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
                request.CreatedAt,
                false))
            .ToListAsync(cancellationToken);

        var ids = items.Select(item => item.Id).ToList();
        var awaitedIds = await db.Requests
            .AsNoTracking()
            .Where(request => ids.Contains(request.Id))
            .Where(awaited)
            .Select(request => request.Id)
            .ToListAsync(cancellationToken);

        return new PagedResult<RequestListItemDto>(
            items.Select(item => item with { NeedsReply = awaitedIds.Contains(item.Id) }).ToList(),
            query.Page,
            query.PageSize,
            totalCount);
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
                Total = group.Count(),
                New = group.Count(request => request.Status == RequestStatus.New),
                InProgress = group.Count(request => request.Status == RequestStatus.InProgress),
                ResolvedEver = group.Count(request => request.Status == RequestStatus.Resolved),
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (counts is null)
        {
            return new MyRequestsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0);
        }

        // Counted on its own, like the answered requests of an Assignee: the answer is in the comments.
        var needsReply = await db.Requests
            .AsNoTracking()
            .Where(request => request.RequesterId == requesterId)
            .Where(RequesterReplies.IsAwaited(db))
            .CountAsync(cancellationToken);

        return new MyRequestsSummaryDto(counts.Active, counts.Waiting, counts.Resolved, needsReply, counts.Total, counts.New, counts.InProgress, counts.ResolvedEver);
    }

    public async Task<PagedResult<AssignedRequestItemDto>> GetAssignedAsync(int assigneeId, AssignedRequestsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var replied = RequesterReplies.HasReplied(db);
        var mine = db.Requests
            .AsNoTracking()
            .Where(request => request.AssigneeId == assigneeId)
            .ApplyFilters(query);
        mine = query.View switch
        {
            // With no status chosen the queue shows open work only. Resolved requests are one filter away.
            AssignedQuickView.Open when query.Status is null => mine.ApplyQuickView(AdminQuickView.Open, now),
            AssignedQuickView.RequesterReplied => mine.Where(replied),
            AssignedQuickView.AtRisk => mine.ApplyQuickView(AdminQuickView.AtRisk, now),
            AssignedQuickView.Overdue => mine.ApplyQuickView(AdminQuickView.Overdue, now),
            _ => mine,
        };

        var totalCount = await mine.CountAsync(cancellationToken);
        var rows = await mine
            .ApplyQueueSort(query, replied)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(request => new
            {
                request.Id,
                request.Reference,
                request.Title,
                SubCategory = request.SubCategory!.Name,
                RequesterName = request.Requester!.FullName,
                request.Priority,
                request.Status,
                request.HoldReason,
                request.SlaTargetMinutes,
                request.SlaConsumedSeconds,
                request.SlaRunStartedAt,
                request.SlaDueAt,
                request.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        var ids = rows.Select(row => row.Id).ToList();
        var repliedIds = await db.Requests
            .AsNoTracking()
            .Where(request => ids.Contains(request.Id))
            .Where(replied)
            .Select(request => request.Id)
            .ToListAsync(cancellationToken);

        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var items = rows
            .Select(row =>
            {
                var sla = SlaCalculator.Evaluate(
                    new Request
                    {
                        Status = row.Status,
                        SlaTargetMinutes = row.SlaTargetMinutes,
                        SlaConsumedSeconds = row.SlaConsumedSeconds,
                        SlaRunStartedAt = row.SlaRunStartedAt,
                        SlaDueAt = row.SlaDueAt,
                    },
                    now,
                    atRiskPercent);

                return new AssignedRequestItemDto(
                    row.Id,
                    row.Reference,
                    row.Title,
                    row.SubCategory,
                    row.RequesterName,
                    row.Priority,
                    row.Status,
                    row.HoldReason,
                    new SlaDto(sla.State, sla.DueAt, sla.TargetMinutes, sla.UsedMinutes, sla.RemainingMinutes),
                    row.CreatedAt,
                    repliedIds.Contains(row.Id));
            })
            .ToList();

        return new PagedResult<AssignedRequestItemDto>(items, query.Page, query.PageSize, totalCount);
    }

    public async Task<AssignedSummaryDto> GetAssignedSummaryAsync(int assigneeId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var weekAgo = now.AddDays(-7);

        var isAvailable = await db.Users.Where(user => user.Id == assigneeId).Select(user => user.IsAvailable).SingleAsync(cancellationToken);
        var subCategories = await db.SubCategories
            .Where(item => item.IsActive && db.AssigneeSubCategories.Any(link => link.AssigneeId == assigneeId && link.SubCategoryId == item.Id))
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .Select(item => item.Name)
            .ToListAsync(cancellationToken);

        var counts = await db.Requests
            .AsNoTracking()
            .Where(request => request.AssigneeId == assigneeId)
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Open = group.Count(request => request.Status != RequestStatus.Resolved),
                AtRisk = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
                OnHold = group.Count(request => request.Status == RequestStatus.BlockedWaitingForApproval),
                ResolvedThisWeek = group.Count(request => request.Status == RequestStatus.Resolved && request.ResolvedAt >= weekAgo),
                Overdue = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now),
                Total = group.Count(),
                New = group.Count(request => request.Status == RequestStatus.New),
                InProgress = group.Count(request => request.Status == RequestStatus.InProgress),
                Resolved = group.Count(request => request.Status == RequestStatus.Resolved),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (counts is null)
        {
            return new AssignedSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, isAvailable, subCategories);
        }

        // Counted on its own: the answer is in the comments, and the database cannot count over a subquery inside the group above.
        var replied = await db.Requests
            .AsNoTracking()
            .Where(request => request.AssigneeId == assigneeId)
            .Where(RequesterReplies.HasReplied(db))
            .CountAsync(cancellationToken);

        return new AssignedSummaryDto(
            counts.Open,
            counts.AtRisk,
            counts.OnHold,
            counts.ResolvedThisWeek,
            counts.Overdue,
            replied,
            counts.Total,
            counts.New,
            counts.InProgress,
            counts.Resolved,
            isAvailable,
            subCategories);
    }

    public async Task<PagedResult<AllRequestItemDto>> GetAllAsync(AllRequestsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var tooLong = query.View == AdminQuickView.ApprovalWaitingTooLong
            ? await AdminQueue.ApprovalsWaitingTooLongAsync(db, settings, now, cancellationToken)
            : [];
        var all = db.Requests
            .AsNoTracking()
            .ApplyFilters(query)
            .ApplyQuickView(query.View, now, tooLong);

        if (query.View == AdminQuickView.ReassignAsked)
        {
            all = all.Where(request => db.ReassignAsks.Any(ask => ask.RequestId == request.Id && ask.Outcome == ReassignAskOutcome.Pending));
        }

        var replied = RequesterReplies.HasReplied(db);
        if (query.View == AdminQuickView.RequesterReplied)
        {
            all = all.Where(replied);
        }

        if (query.AssigneeId is { } assigneeId)
        {
            all = all.Where(request => request.AssigneeId == assigneeId);
        }

        var totalCount = await all.CountAsync(cancellationToken);
        var items = await all
            .ApplySort(query)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(request => new AllRequestItemDto(
                request.Id,
                request.Reference,
                request.Title,
                request.SubCategory!.Name,
                request.Requester!.FullName,
                request.Priority,
                request.Status,
                request.HoldReason,
                request.AssigneeId,
                request.Assignee != null ? request.Assignee.FullName : null,
                request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now,
                request.CreatedAt,
                db.ReassignAsks.Any(ask => ask.RequestId == request.Id && ask.Outcome == ReassignAskOutcome.Pending),
                false))
            .ToListAsync(cancellationToken);

        var ids = items.Select(item => item.Id).ToList();
        var repliedIds = await db.Requests
            .AsNoTracking()
            .Where(request => ids.Contains(request.Id))
            .Where(replied)
            .Select(request => request.Id)
            .ToListAsync(cancellationToken);

        return new PagedResult<AllRequestItemDto>(
            items.Select(item => item with { RequesterReplied = repliedIds.Contains(item.Id) }).ToList(),
            query.Page,
            query.PageSize,
            totalCount);
    }

    public async Task<AllRequestsSummaryDto> GetAllSummaryAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var tooLong = await AdminQueue.ApprovalsWaitingTooLongAsync(db, settings, now, cancellationToken);
        return await AdminQueue.CountAsync(db, now, tooLong, cancellationToken);
    }

    public async Task<RequestDetailDto> GetByIdAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        await EnsureAccessAsync(userId, role, id, cancellationToken);
        return await LoadDetailAsync(userId, role, id, cancellationToken);
    }

    public async Task<IReadOnlyList<HistoryEntryDto>> GetHistoryAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        await EnsureAccessAsync(userId, role, id, cancellationToken);

        return await db.RequestHistories
            .AsNoTracking()
            .Where(history => history.RequestId == id)
            .VisibleTo(role)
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

        if (owner is null
            || !RequestPermissions.CanView(owner.RequesterId, owner.AssigneeId, userId, role, await db.IsApproverAsync(id, userId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }
    }

    private async Task<RequestDetailDto> LoadDetailAsync(int userId, string role, int id, CancellationToken cancellationToken)
    {
        var row = await db.Requests
            .AsNoTracking()
            .Where(request => request.Id == id)
            .Select(request => new
            {
                Entity = request,
                Category = request.SubCategory!.Category!.Name,
                SubCategory = request.SubCategory!.Name,
                request.SubCategory!.MinimumPriority,
                RequesterName = request.Requester!.FullName,
                AssigneeName = request.Assignee != null ? request.Assignee.FullName : null,
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Request not found.");

        var request = row.Entity;
        var isApprover = await db.IsApproverAsync(request.Id, userId, cancellationToken);
        var now = clock.GetUtcNow();
        var sla = SlaCalculator.Evaluate(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));
        var pendingApproverId = await db.RequestApprovals
            .AsNoTracking()
            .Where(approval => approval.RequestId == request.Id && approval.Decision == ApprovalDecision.Pending)
            .Select(approval => (int?)approval.ApproverId)
            .FirstOrDefaultAsync(cancellationToken);
        var canDecide = pendingApproverId is not null
            && userId != request.RequesterId
            && (role == Roles.Admin || pendingApproverId == userId);
        var reassignAsk = RequestPermissions.IsStaff(role)
            ? await db.ReassignAsks
                .AsNoTracking()
                .Where(ask => ask.RequestId == request.Id && ask.Outcome == ReassignAskOutcome.Pending)
                .Select(ask => new PendingReassignAskDto(ask.AskedBy!.FullName, ask.Reason, ask.AskedAt))
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var state = new RequestState(request.Status, request.HoldReason, request.ResolutionType, request.RequesterId, request.AssigneeId, request.Priority, isApprover, canDecide, reassignAsk is not null);
        var actions = RequestPermissions.ActionsFor(state, userId, role);
        var priorityOptions = actions.Contains(RequestAction.ChangePriority)
            ? Enum.GetValues<Priority>()
                .Where(option => option != request.Priority && option <= row.MinimumPriority)
                .Select(option => new PriorityOptionDto(option, settings.GetSlaTargetMinutes(option)))
                .ToList()
            : [];

        var assigneeOptions = actions.Contains(RequestAction.Assign)
            ? await LoadAssigneeOptionsAsync(request.AssigneeId, cancellationToken)
            : [];

        var approval = await LoadApprovalAsync(request.Id, cancellationToken);

        // The Requester and support see how it was rated. An approver reading someone else's request does not.
        var rating = userId == request.RequesterId || RequestPermissions.IsStaff(role)
            ? await db.RequestRatings.AsNoTracking()
                .Where(item => item.RequestId == request.Id)
                .Select(item => new RatingDto(item.Score, item.Comment, item.RatedAt))
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        var requesterReplied = await db.Requests
            .AsNoTracking()
            .Where(item => item.Id == request.Id)
            .AnyAsync(RequesterReplies.HasReplied(db), cancellationToken);

        return new RequestDetailDto(
            request.Id,
            request.Reference,
            request.Title,
            request.Description,
            row.Category,
            row.SubCategory,
            request.Priority,
            request.Status,
            request.HoldReason,
            row.RequesterName,
            row.AssigneeName,
            request.AssetTag,
            request.DeviceType,
            request.TargetSystem,
            request.VpnStartDate,
            request.VpnDurationMonths,
            request.VpnReason,
            request.VpnExpiryDate,
            approval,
            request.SlaTargetMinutes,
            request.CreatedAt,
            request.UpdatedAt,
            request.ResolvedAt,
            row.MinimumPriority,
            request.ReopenCount,
            new SlaDto(sla.State, sla.DueAt, sla.TargetMinutes, sla.UsedMinutes, sla.RemainingMinutes),
            actions,
            priorityOptions,
            assigneeOptions,
            rating,
            Convert.ToBase64String(request.RowVersion),
            requesterReplied,
            reassignAsk);
    }

    /// <summary>The pending approval of the request, or else the latest one that was decided.</summary>
    private async Task<ApprovalDto?> LoadApprovalAsync(int requestId, CancellationToken cancellationToken) =>
        await db.RequestApprovals
            .AsNoTracking()
            .Where(approval => approval.RequestId == requestId)
            .OrderBy(approval => approval.Decision == ApprovalDecision.Pending ? 0 : 1)
            .ThenByDescending(approval => approval.RequestedAt)
            .ThenByDescending(approval => approval.Id)
            .Select(approval => new ApprovalDto(
                approval.Id,
                approval.Kind,
                approval.Approver!.FullName,
                approval.ApproverType,
                approval.RequestedAt,
                approval.Decision,
                approval.DecidedBy != null ? approval.DecidedBy.FullName : null,
                approval.DecidedAt,
                approval.DecisionReason,
                approval.AiSummary,
                approval.RequestedBy != null ? approval.RequestedBy.FullName : null,
                approval.RequestNote))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Every active Assignee with their open requests, for the Admin's assign list (US-8.4).</summary>
    private async Task<IReadOnlyList<AssigneeOptionDto>> LoadAssigneeOptionsAsync(int? currentAssigneeId, CancellationToken cancellationToken)
    {
        var options = await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Assignee)))
            .OrderBy(user => user.FullName)
            .Select(user => new AssigneeOptionDto(
                user.Id,
                user.FullName,
                db.Requests.Count(item => item.AssigneeId == user.Id && item.Status != RequestStatus.Resolved),
                user.IsAvailable,
                user.Id == currentAssigneeId))
            .ToListAsync(cancellationToken);

        return options;
    }
}
