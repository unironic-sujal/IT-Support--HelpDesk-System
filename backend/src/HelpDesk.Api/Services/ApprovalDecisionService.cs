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

public interface IApprovalDecisionService
{
    Task<IReadOnlyList<PendingApprovalDto>> GetPendingAsync(int userId, string role, CancellationToken cancellationToken);

    Task<ApprovalSummaryDto> GetSummaryAsync(int userId, string role, CancellationToken cancellationToken);

    Task<RequestDetailDto> ApproveAsync(int actorId, string role, int requestId, ApproveRequestDto dto, CancellationToken cancellationToken);

    Task<RequestDetailDto> RejectAsync(int actorId, string role, int requestId, RejectRequestDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// Approve and reject (US-9.2 to 9.5, US-9.7). Order of refusal: 403 when the actor is the requester (nobody approves their
/// own request), 404 when the request is outside what the actor may decide, 409 when it was already decided. A refused
/// decision writes nothing.
/// </summary>
public sealed class ApprovalDecisionService(
    AppDbContext db,
    IRequestService requests,
    IAssignmentService assignment,
    ISettingsService settings,
    TimeProvider clock,
    IRequestNotifier notifier) : IApprovalDecisionService
{
    public async Task<IReadOnlyList<PendingApprovalDto>> GetPendingAsync(int userId, string role, CancellationToken cancellationToken)
    {
        var rows = await PendingFor(userId, role)
            .OrderBy(approval => approval.RequestedAt)
            .ThenBy(approval => approval.Id)
            .Select(approval => new
            {
                Approval = approval,
                Request = approval.Request!,
                SubCategory = approval.Request!.SubCategory!.Name,
                RequesterName = approval.Request.Requester!.FullName,
                AssigneeName = approval.Request.Assignee != null ? approval.Request.Assignee.FullName : null,
                AskedByName = approval.RequestedBy != null ? approval.RequestedBy.FullName : null,
            })
            .ToListAsync(cancellationToken);

        var now = clock.GetUtcNow();
        return rows
            .Select(row =>
            {
                var request = row.Request;
                var months = request.VpnDurationMonths;
                return new PendingApprovalDto(
                    row.Approval.Id,
                    request.Id,
                    request.Reference,
                    request.Title,
                    row.SubCategory,
                    row.RequesterName,
                    row.Approval.Kind,
                    row.Approval.ApproverType,
                    row.Approval.RequestedAt,
                    row.Approval.Kind == ApprovalKind.AssigneeHold ? row.AskedByName ?? row.AssigneeName : null,
                    row.Approval.RequestNote,
                    !string.IsNullOrWhiteSpace(request.VpnReason) ? request.VpnReason : request.Description,
                    request.TargetSystem,
                    request.VpnStartDate,
                    months,
                    request.VpnStartDate is { } start && months is { } count ? start.AddMonths(count).AddDays(-1) : null,
                    row.Approval.AiSummary,
                    Convert.ToBase64String(request.RowVersion),
                    ApprovalReminderService.DueAt(row.Approval.RequestedAt, settings) <= now);
            })
            .ToList();
    }

    public async Task<ApprovalSummaryDto> GetSummaryAsync(int userId, string role, CancellationToken cancellationToken)
    {
        var pending = await PendingFor(userId, role).CountAsync(cancellationToken);
        var canApprove = role == Roles.Admin
            || pending > 0
            || await db.Users.AnyAsync(user => user.ReportingManagerId == userId && user.IsActive, cancellationToken)
            || await db.RequestApprovals.AnyAsync(approval => approval.ApproverId == userId, cancellationToken);

        return new ApprovalSummaryDto(canApprove, pending, settings.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays));
    }

    public Task<RequestDetailDto> ApproveAsync(int actorId, string role, int requestId, ApproveRequestDto dto, CancellationToken cancellationToken) =>
        DecideAsync(actorId, role, requestId, ApprovalDecision.Approved, dto.Reason, dto.RowVersion, cancellationToken);

    public Task<RequestDetailDto> RejectAsync(int actorId, string role, int requestId, RejectRequestDto dto, CancellationToken cancellationToken) =>
        DecideAsync(actorId, role, requestId, ApprovalDecision.Rejected, dto.Reason, dto.RowVersion, cancellationToken);

    /// <summary>What waits for this user: their own approvals, or every one for an Admin. Never their own requests.</summary>
    private IQueryable<RequestApproval> PendingFor(int userId, string role) =>
        db.RequestApprovals
            .AsNoTracking()
            .Where(approval => approval.Decision == ApprovalDecision.Pending
                && approval.Request!.RequesterId != userId
                && (role == Roles.Admin || approval.ApproverId == userId));

    private async Task<RequestDetailDto> DecideAsync(
        int actorId,
        string role,
        int requestId,
        ApprovalDecision decision,
        string? reason,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        var request = await db.Requests
            .Include(item => item.SubCategory)
            .FirstOrDefaultAsync(item => item.Id == requestId, cancellationToken)
            ?? throw new NotFoundException("Request not found.");

        var approvals = await db.RequestApprovals.Where(item => item.RequestId == requestId).ToListAsync(cancellationToken);

        if (request.RequesterId == actorId)
        {
            throw new ForbiddenException("You cannot approve or reject your own request.");
        }

        if (role != Roles.Admin && approvals.All(item => item.ApproverId != actorId))
        {
            throw new NotFoundException("Request not found.");
        }

        var pending = approvals.FirstOrDefault(item => item.Decision == ApprovalDecision.Pending)
            ?? throw new ConflictException("This request has already been decided.");

        if (role != Roles.Admin && pending.ApproverId != actorId)
        {
            throw new NotFoundException("Request not found.");
        }

        if (rowVersion is not null)
        {
            db.Entry(request).Property(item => item.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
        }

        var now = clock.GetUtcNow();
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        pending.Decision = decision;
        pending.DecidedById = actorId;
        pending.DecidedAt = now;
        pending.DecisionReason = cleanReason;
        request.UpdatedAt = now;

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = decision == ApprovalDecision.Approved ? HistoryEventType.Approved : HistoryEventType.Rejected,
            NewValue = decision.ToString(),
            Reason = cleanReason,
            ActorUserId = actorId,
            CreatedAt = now,
        });

        if (decision == ApprovalDecision.Approved && cleanReason is not null)
        {
            // The approver's note is part of the conversation, so the Requester and the Assignee read it where they talk.
            db.RequestComments.Add(new RequestComment
            {
                RequestId = request.Id,
                AuthorId = actorId,
                Body = cleanReason,
                IsInternal = false,
                Kind = CommentKind.Approval,
                CreatedAt = now,
            });
        }

        try
        {
            if (decision == ApprovalDecision.Rejected)
            {
                Reject(request, now, actorId, cleanReason!);
                await ReassignAskService.ClosePendingAsync(db, request.Id, ReassignAskOutcome.RequestClosed, actorId, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
            else if (pending.Kind == ApprovalKind.AssigneeHold)
            {
                Resume(request, now);
                await db.SaveChangesAsync(cancellationToken);
            }
            else
            {
                await ApproveAndAssignAsync(request, now, cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("This request was just decided or changed by someone else. Reload it to see the result.");
        }

        await notifier.ApprovalDecidedAsync(request.Id, pending.Id, actorId);
        return await requests.GetByIdAsync(actorId, role, requestId, cancellationToken);
    }

    /// <summary>US-9.4 AC2 and AC3: auto-assign; with no Assignee available the request moves to New and the Admins are told.</summary>
    private Task ApproveAndAssignAsync(Request request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var from = request.Status;
        request.HoldReason = null;
        return assignment.SaveWithAssignmentAsync(
            request,
            now,
            assigned =>
            {
                request.Status = assigned is null ? RequestStatus.New : RequestStatus.InProgress;
                SlaCalculator.Start(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));
                AddStatusChange(request, from, request.Status, "Approved", null, now);
            },
            cancellationToken);
    }

    /// <summary>US-9.7 AC2: the hold ends and the request is In Progress again with the same Assignee.</summary>
    private void Resume(Request request, DateTimeOffset now)
    {
        var from = request.Status;
        request.Status = RequestStatus.InProgress;
        request.HoldReason = null;
        SlaCalculator.Start(request, now, settings.GetInt(SettingKeys.SlaAtRiskPercent));
        AddStatusChange(request, from, request.Status, "Approved", null, now);
    }

    /// <summary>US-9.5: closed as Resolved with the approver's reason, and it cannot be reopened (DD-4).</summary>
    private void Reject(Request request, DateTimeOffset now, int actorId, string reason)
    {
        var from = request.Status;
        request.Status = RequestStatus.Resolved;
        request.HoldReason = null;
        request.ResolutionType = ResolutionType.RejectedByApprover;
        request.ResolvedAt = now;
        SlaCalculator.Pause(request, now);
        AddStatusChange(request, from, request.Status, "Rejected by the approver", null, now);

        db.RequestComments.Add(new RequestComment
        {
            RequestId = request.Id,
            AuthorId = actorId,
            Body = reason,
            IsInternal = false,
            Kind = CommentKind.Rejection,
            CreatedAt = now,
        });
    }

    private void AddStatusChange(Request request, RequestStatus from, RequestStatus to, string reason, int? actorId, DateTimeOffset now) =>
        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.StatusChanged,
            OldValue = from.ToString(),
            NewValue = to.ToString(),
            Reason = reason,
            ActorUserId = actorId,
            CreatedAt = now,
        });
}
