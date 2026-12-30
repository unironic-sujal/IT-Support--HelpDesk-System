using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>
/// The Admin's counts of the queue. The All Requests tabs and the Dashboard both read them from here, so a figure on the
/// Dashboard always equals the rows of the list it links to (US-15.1 AC4).
/// </summary>
public static class AdminQueue
{
    /// <summary>The requests whose approval has waited past the reminder time (2 working days). Few are ever pending, so this is worked out in memory.</summary>
    public static async Task<IReadOnlyList<int>> ApprovalsWaitingTooLongAsync(AppDbContext db, ISettingsService settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var afterDays = settings.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays);
        var pending = await db.RequestApprovals
            .AsNoTracking()
            .Where(approval => approval.Decision == ApprovalDecision.Pending && approval.RequestedAt <= now.AddDays(-afterDays))
            .Select(approval => new { approval.RequestId, approval.RequestedAt })
            .ToListAsync(cancellationToken);

        return pending
            .Where(approval => ApprovalReminderService.DueAt(approval.RequestedAt, settings) <= now)
            .Select(approval => approval.RequestId)
            .Distinct()
            .ToList();
    }

    public static async Task<AllRequestsSummaryDto> CountAsync(AppDbContext db, DateTimeOffset now, IReadOnlyCollection<int> approvalsWaitingTooLong, CancellationToken cancellationToken)
    {
        var counts = await db.Requests
            .AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new
            {
                All = group.Count(),
                Open = group.Count(request => request.Status != RequestStatus.Resolved),
                Unassigned = group.Count(request => request.AssigneeId == null && request.Status != RequestStatus.Resolved),
                Waiting = group.Count(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Approval),
                AtRisk = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
                Overdue = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now),
                Reopened = group.Count(request => request.ReopenCount > 0),
                Resolved = group.Count(request => request.Status == RequestStatus.Resolved),
            })
            .FirstOrDefaultAsync(cancellationToken);

        // These two are counted apart: SQL Server cannot count over a subquery. An ask ends with its request, so every pending one is of an open request.
        var reassignAsked = await db.ReassignAsks.CountAsync(ask => ask.Outcome == ReassignAskOutcome.Pending, cancellationToken);
        var requesterReplied = await db.Requests.AsNoTracking().Where(RequesterReplies.HasReplied(db)).CountAsync(cancellationToken);

        return counts is null
            ? new AllRequestsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            : new AllRequestsSummaryDto(counts.All, counts.Open, counts.Unassigned, counts.Waiting, approvalsWaitingTooLong.Count, counts.AtRisk, counts.Overdue, counts.Reopened, counts.Resolved, reassignAsked, requesterReplied);
    }
}
