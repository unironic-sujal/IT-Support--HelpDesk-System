using FluentValidation;
using FluentValidation.Results;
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

public interface IRequestWorkflowService
{
    Task<RequestDetailDto> ChangeStatusAsync(int actorId, string role, int id, ChangeStatusDto dto, CancellationToken cancellationToken);

    Task<RequestDetailDto> ReopenAsync(int actorId, string role, int id, ReopenRequestDto dto, CancellationToken cancellationToken);

    Task<RequestDetailDto> ChangePriorityAsync(int actorId, string role, int id, ChangePriorityDto dto, CancellationToken cancellationToken);

    Task<RequestDetailDto> AssignAsync(int actorId, string role, int id, AssignRequestDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// Status changes, reopen and priority changes (US-7.1 to 7.5, US-5.2, US-5.3). Order of refusal: 404 when the
/// request is outside the user's visibility, 403 when the role may not do this at all, 409 when the change is
/// not valid for the current status, 400 for a bad value. A refused change writes nothing.
/// </summary>
public sealed class RequestWorkflowService(
    AppDbContext db,
    IRequestService requests,
    IApprovalService approvals,
    ISettingsService settings,
    TimeProvider clock,
    IRequestNotifier notifier) : IRequestWorkflowService
{
    public async Task<RequestDetailDto> ChangeStatusAsync(int actorId, string role, int id, ChangeStatusDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, id, dto.RowVersion, cancellationToken);

        if (!RequestPermissions.IsStaff(role))
        {
            throw new ForbiddenException("Requesters can only reopen their own resolved requests.");
        }

        var from = request.Status;
        var to = dto.ToStatus;
        if (!StatusTransitions.IsAllowed(from, to, RequestPermissions.ActorFor(role), request.HoldReason))
        {
            throw new ConflictException(RefusalMessage(from, request.HoldReason, to));
        }

        if (from == RequestStatus.New && to == RequestStatus.InProgress && request.AssigneeId is null)
        {
            throw new ConflictException("Assign the request to someone before starting work on it.");
        }

        var now = clock.GetUtcNow();
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var holdReason = to == RequestStatus.BlockedWaitingForApproval ? dto.HoldReason : null;

        request.Status = to;
        request.HoldReason = holdReason;
        request.UpdatedAt = now;

        switch (to)
        {
            case RequestStatus.InProgress:
                SlaCalculator.Start(request, now, atRiskPercent);
                break;
            case RequestStatus.BlockedWaitingForApproval:
                SlaCalculator.Pause(request, now);
                break;
            case RequestStatus.Resolved:
                SlaCalculator.Pause(request, now);
                request.ResolutionType = ResolutionType.Completed;
                request.ResolvedAt = now;
                await ReassignAskService.ClosePendingAsync(db, request.Id, ReassignAskOutcome.RequestClosed, actorId, now, cancellationToken);
                break;
        }

        var startedHold = to == RequestStatus.BlockedWaitingForApproval && holdReason == HoldReason.Approval;

        if (to == RequestStatus.Resolved && request.VpnStartDate is { } start && request.VpnDurationMonths is { } months)
        {
            // The access ends the day before the same date a month count later (1 Dec for 3 months ends on 28 Feb), US-14.3.
            request.VpnExpiryDate = start.AddMonths(months).AddDays(-1);
            db.RequestHistories.Add(new RequestHistory
            {
                RequestId = request.Id,
                EventType = HistoryEventType.VpnExpirySet,
                NewValue = request.VpnExpiryDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ActorUserId = actorId,
                CreatedAt = now,
            });
        }

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.StatusChanged,
            OldValue = from.ToString(),
            NewValue = to.ToString(),
            Reason = holdReason?.ToString(),
            ActorUserId = actorId,
            CreatedAt = now,
        });
        AddComment(
            request.Id,
            actorId,
            dto.Comment,
            now,
            to switch
            {
                RequestStatus.BlockedWaitingForApproval => CommentKind.OnHold,
                RequestStatus.Resolved => CommentKind.Resolution,
                _ => CommentKind.Reply,
            },
            holdReason);
        if (startedHold)
        {
            await approvals.StartHoldAsync(request, actorId, dto.Comment, now, cancellationToken);
        }

        await SaveAsync(cancellationToken);
        await notifier.StatusChangedAsync(request.Id, from, dto.Comment, actorId);
        if (startedHold)
        {
            await notifier.ApprovalRequestedAsync(request.Id, actorId);
        }

        return await requests.GetByIdAsync(actorId, role, id, cancellationToken);
    }

    public async Task<RequestDetailDto> ReopenAsync(int actorId, string role, int id, ReopenRequestDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, id, dto.RowVersion, cancellationToken);

        if (role is not (Roles.Requester or Roles.Admin) || (role == Roles.Requester && request.RequesterId != actorId))
        {
            throw new ForbiddenException("Only the requester or an Admin can reopen a request.");
        }

        if (request.Status != RequestStatus.Resolved)
        {
            throw new ConflictException($"Only a resolved request can be reopened. This one is {StatusTransitions.Label(request.Status, request.HoldReason)}.");
        }

        if (request.ResolutionType == ResolutionType.RejectedByApprover)
        {
            throw new ConflictException("This request was closed because its approval was rejected. Raise a new request instead.");
        }

        var now = clock.GetUtcNow();
        request.Status = RequestStatus.InProgress;
        request.ResolvedAt = null;
        request.ResolutionType = null;
        request.ReopenCount++;
        request.UpdatedAt = now;
        SlaCalculator.Start(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));

        // The next resolution gets a fresh rating. The history still shows what was said.
        var rating = await db.RequestRatings.FirstOrDefaultAsync(item => item.RequestId == request.Id, cancellationToken);
        if (rating is not null)
        {
            db.RequestRatings.Remove(rating);
        }

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.Reopened,
            OldValue = nameof(RequestStatus.Resolved),
            NewValue = nameof(RequestStatus.InProgress),
            Reason = dto.Reason.Trim(),
            ActorUserId = actorId,
            CreatedAt = now,
        });
        // The reason is also the first thing the Assignee should read, so it goes in the conversation too.
        AddComment(request.Id, actorId, dto.Reason, now, CommentKind.Reopening, null);

        await SaveAsync(cancellationToken);
        await notifier.ReopenedAsync(request.Id, dto.Reason, actorId);
        return await requests.GetByIdAsync(actorId, role, id, cancellationToken);
    }

    public async Task<RequestDetailDto> ChangePriorityAsync(int actorId, string role, int id, ChangePriorityDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, id, dto.RowVersion, cancellationToken);

        if (!RequestPermissions.IsStaff(role))
        {
            throw new ForbiddenException("Only an Assignee or an Admin can change the priority.");
        }

        if (request.Status == RequestStatus.Resolved)
        {
            throw new ConflictException("The priority of a resolved request cannot be changed. Reopen it first.");
        }

        if (dto.Priority == request.Priority)
        {
            throw Invalid(nameof(ChangePriorityDto.Priority), $"The request already has {request.Priority} priority.");
        }

        var minimum = request.SubCategory!.MinimumPriority;
        if (dto.Priority > minimum)
        {
            throw Invalid(
                nameof(ChangePriorityDto.Priority),
                $"{request.SubCategory.Name} requests cannot be set below {minimum} priority.");
        }

        var now = clock.GetUtcNow();
        var old = request.Priority;
        request.Priority = dto.Priority;
        request.UpdatedAt = now;
        SlaCalculator.Retarget(request, settings.GetSlaTargetMinutes(dto.Priority), now, settings.GetInt(SettingKeys.SlaAtRiskPercent));

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.PriorityChanged,
            OldValue = old.ToString(),
            NewValue = dto.Priority.ToString(),
            Reason = dto.Reason.Trim(),
            ActorUserId = actorId,
            CreatedAt = now,
        });

        await SaveAsync(cancellationToken);
        return await requests.GetByIdAsync(actorId, role, id, cancellationToken);
    }

    public async Task<RequestDetailDto> AssignAsync(int actorId, string role, int id, AssignRequestDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, id, dto.RowVersion, cancellationToken);

        if (role != Roles.Admin)
        {
            throw new ForbiddenException("Only an Admin can assign a request.");
        }

        if (request.Status == RequestStatus.Resolved)
        {
            throw new ConflictException("A resolved request cannot be assigned. Reopen it first.");
        }

        var assignee = await db.Users
            .FirstOrDefaultAsync(
                user => user.Id == dto.AssigneeId
                    && user.IsActive
                    && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                        && db.Roles.Any(item => item.Id == userRole.RoleId && item.Name == Roles.Assignee)),
                cancellationToken)
            ?? throw Invalid(nameof(AssignRequestDto.AssigneeId), "Choose an active Assignee.");

        if (request.AssigneeId == assignee.Id)
        {
            throw Invalid(nameof(AssignRequestDto.AssigneeId), $"The request is already assigned to {assignee.FullName}.");
        }

        var previous = request.AssigneeId is null
            ? null
            : await db.Users.Where(user => user.Id == request.AssigneeId).Select(user => user.FullName).FirstOrDefaultAsync(cancellationToken);

        var now = clock.GetUtcNow();
        request.AssigneeId = assignee.Id;
        request.AssignedAt = now;
        request.UpdatedAt = now;
        assignee.LastAssignedAt = now;
        var ask = await ReassignAskService.ClosePendingAsync(db, request.Id, ReassignAskOutcome.Reassigned, actorId, now, cancellationToken);

        // An approved request that waited in New because nobody was available starts as soon as it has an Assignee (US-8.4 AC3).
        var startsNow = request.Status == RequestStatus.New
            && await db.RequestApprovals.AnyAsync(
                approval => approval.RequestId == request.Id && approval.Decision == ApprovalDecision.Approved,
                cancellationToken);
        if (startsNow)
        {
            request.Status = RequestStatus.InProgress;
            SlaCalculator.Start(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));
        }

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.Assigned,
            OldValue = previous,
            NewValue = assignee.FullName,
            ActorUserId = actorId,
            CreatedAt = now,
        });

        if (startsNow)
        {
            db.RequestHistories.Add(new RequestHistory
            {
                RequestId = request.Id,
                EventType = HistoryEventType.StatusChanged,
                OldValue = nameof(RequestStatus.New),
                NewValue = nameof(RequestStatus.InProgress),
                Reason = "Approved request assigned",
                ActorUserId = actorId,
                CreatedAt = now,
            });
        }

        await SaveAsync(cancellationToken);
        await notifier.AssignedAsync(request.Id, actorId);
        if (ask is not null)
        {
            await notifier.ReassignAcceptedAsync(request.Id, ask.Id, actorId);
        }

        return await requests.GetByIdAsync(actorId, role, id, cancellationToken);
    }

    private async Task<Request> LoadAsync(int actorId, string role, int id, string? rowVersion, CancellationToken cancellationToken)
    {
        var request = await db.Requests
            .Include(item => item.SubCategory)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, actorId, role, await db.IsApproverAsync(id, actorId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (rowVersion is not null)
        {
            // EF adds this value to the UPDATE, so a request changed since the screen loaded it is refused.
            db.Entry(request).Property(item => item.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
        }

        return request;
    }

    private void AddComment(int requestId, int authorId, string? body, DateTimeOffset now, CommentKind kind, HoldReason? holdReason)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        db.RequestComments.Add(new RequestComment
        {
            RequestId = requestId,
            AuthorId = authorId,
            Body = body.Trim(),
            IsInternal = false,
            Kind = kind,
            HoldReason = kind == CommentKind.OnHold ? holdReason : null,
            CreatedAt = now,
        });
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsSaveConflict())
        {
            // The duplicate is a second approval: two holds sent at once both insert one, before the request's version is compared.
            throw new ConflictException("This request was changed by someone else. Reload it and try again.");
        }
    }

    private static string RefusalMessage(RequestStatus from, HoldReason? holdReason, RequestStatus to) =>
        from == RequestStatus.BlockedWaitingForApproval && to == RequestStatus.InProgress && holdReason == HoldReason.Approval
            ? "A request waiting for approval continues when the approval is decided."
            : $"A request that is {StatusTransitions.Label(from, holdReason)} cannot be changed to {StatusTransitions.Label(to)}.";

    private static ValidationException Invalid(string field, string message) =>
        new([new ValidationFailure(field, message)]);
}
