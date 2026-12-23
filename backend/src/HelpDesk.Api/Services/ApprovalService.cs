using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IApprovalService
{
    /// <summary>
    /// Puts a new request that needs approval on hold (Blocked / Waiting for Approval, reason Approval) and records who
    /// must decide: the requester's reporting manager, or an Admin when there is none (US-9.1, DD-12). Nothing is
    /// saved: the caller saves it together with the request. The request has no Assignee and its SLA clock does not run.
    /// </summary>
    Task<RequestApproval> StartAsync(Request request, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// An Assignee (or Admin) put an In Progress request on hold for approval (US-9.7). An Admin decides. Adds the approval
    /// and its history entry; the caller has already changed the status and saves everything together. The note is what the
    /// person wrote to the approver, kept on the approval so it is shown where the decision is made.
    /// </summary>
    Task<RequestApproval> StartHoldAsync(Request request, int actorId, string? note, DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed class ApprovalService(AppDbContext db) : IApprovalService
{
    public async Task<RequestApproval> StartAsync(Request request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (approver, type) = await ChooseApproverAsync(request.RequesterId, cancellationToken);

        request.Status = RequestStatus.BlockedWaitingForApproval;
        request.HoldReason = HoldReason.Approval;
        SlaCalculator.Pause(request, now);

        var approval = new RequestApproval
        {
            Request = request,
            Kind = ApprovalKind.SubCategoryApproval,
            ApproverId = approver.Id,
            ApproverType = type,
            RequestedAt = now,
        };
        db.RequestApprovals.Add(approval);

        db.RequestHistories.Add(new RequestHistory
        {
            Request = request,
            EventType = HistoryEventType.StatusChanged,
            OldValue = nameof(RequestStatus.New),
            NewValue = nameof(RequestStatus.BlockedWaitingForApproval),
            Reason = nameof(HoldReason.Approval),
            ActorUserId = null,
            CreatedAt = now,
        });
        db.RequestHistories.Add(new RequestHistory
        {
            Request = request,
            EventType = HistoryEventType.ApprovalRequested,
            NewValue = approver.FullName,
            Reason = type == ApproverType.ReportingManager ? "Reporting manager" : "No reporting manager, so an Admin decides",
            ActorUserId = null,
            CreatedAt = now,
        });

        return approval;
    }

    public async Task<RequestApproval> StartHoldAsync(Request request, int actorId, string? note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var admin = await FirstAdminAsync(request.RequesterId, cancellationToken)
            ?? throw new ConflictException("No Admin is available to approve this request right now. Please try again later.");
        var actorName = await db.Users.Where(user => user.Id == actorId).Select(user => user.FullName).FirstAsync(cancellationToken);

        var approval = new RequestApproval
        {
            RequestId = request.Id,
            Kind = ApprovalKind.AssigneeHold,
            ApproverId = admin.Id,
            ApproverType = ApproverType.Admin,
            RequestedAt = now,
            RequestedById = actorId,
            RequestNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };
        db.RequestApprovals.Add(approval);

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = request.Id,
            EventType = HistoryEventType.ApprovalRequested,
            NewValue = admin.FullName,
            Reason = $"Asked by {actorName}; an Admin decides",
            ActorUserId = actorId,
            CreatedAt = now,
        });

        return approval;
    }

    private Task<ApplicationUser?> FirstAdminAsync(int requesterId, CancellationToken cancellationToken) =>
        db.Users
            .Where(user => user.IsActive
                && user.Id != requesterId
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Admin)))
            .OrderBy(user => user.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<(ApplicationUser Approver, ApproverType Type)> ChooseApproverAsync(int requesterId, CancellationToken cancellationToken)
    {
        var managerId = await db.Users
            .Where(user => user.Id == requesterId)
            .Select(user => user.ReportingManagerId)
            .FirstOrDefaultAsync(cancellationToken);

        if (managerId is { } id && id != requesterId)
        {
            var manager = await db.Users.FirstOrDefaultAsync(user => user.Id == id && user.IsActive, cancellationToken);
            if (manager is not null)
            {
                return (manager, ApproverType.ReportingManager);
            }
        }

        var admin = await FirstAdminAsync(requesterId, cancellationToken);

        return admin is null
            ? throw new ConflictException("Nobody is available to approve this request right now. Please try again later or contact support.")
            : (admin, ApproverType.AdminFallback);
    }
}
