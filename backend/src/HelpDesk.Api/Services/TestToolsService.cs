using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ITestToolsService
{
    /// <summary>Makes the pending approval of a request look `days` days older, so the reminder can be tried without waiting.</summary>
    Task BackdateApprovalAsync(int requestId, int days, CancellationToken cancellationToken);

    /// <summary>Makes the hold of a request that waits for the Requester's answer look `days` days older, so the reply reminder can be tried without waiting.</summary>
    Task BackdateHoldAsync(int requestId, int days, CancellationToken cancellationToken);

    /// <summary>Makes the running service level clock of a request look `minutes` minutes older, so the warnings can be tried without waiting.</summary>
    Task BackdateSlaAsync(int requestId, int minutes, CancellationToken cancellationToken);
}

/// <summary>Helpers for automated tests only. Reachable only when Features:TestEndpoints is on.</summary>
public sealed class TestToolsService(AppDbContext db) : ITestToolsService
{
    public async Task BackdateApprovalAsync(int requestId, int days, CancellationToken cancellationToken)
    {
        var approval = await db.RequestApprovals
            .FirstOrDefaultAsync(item => item.RequestId == requestId && item.Decision == ApprovalDecision.Pending, cancellationToken)
            ?? throw new NotFoundException("No approval is waiting for that request.");

        approval.RequestedAt = approval.RequestedAt.AddDays(-days);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task BackdateSlaAsync(int requestId, int minutes, CancellationToken cancellationToken)
    {
        var request = await db.Requests.FirstOrDefaultAsync(item => item.Id == requestId && item.SlaRunStartedAt != null, cancellationToken)
            ?? throw new NotFoundException("The clock of that request is not running.");

        request.SlaRunStartedAt = request.SlaRunStartedAt!.Value.AddMinutes(-minutes);
        request.SlaAtRiskAt = request.SlaAtRiskAt?.AddMinutes(-minutes);
        request.SlaDueAt = request.SlaDueAt?.AddMinutes(-minutes);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task BackdateHoldAsync(int requestId, int days, CancellationToken cancellationToken)
    {
        var held = await db.Requests.AnyAsync(
            item => item.Id == requestId && item.Status == RequestStatus.BlockedWaitingForApproval && item.HoldReason == HoldReason.Information,
            cancellationToken);
        var changes = held
            ? await db.RequestHistories
                .Where(item => item.RequestId == requestId && item.EventType == HistoryEventType.StatusChanged)
                .ToListAsync(cancellationToken)
            : [];
        if (changes.Count == 0)
        {
            throw new NotFoundException("That request is not waiting for the Requester's answer.");
        }

        // Every status change moves back together, so the hold, the latest of them, is the one that looks old.
        foreach (var change in changes)
        {
            change.CreatedAt = change.CreatedAt.AddDays(-days);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
