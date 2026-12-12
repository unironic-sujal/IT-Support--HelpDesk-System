using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ITestToolsService
{
    /// <summary>Makes the pending approval of a request look `days` days older, so the reminder can be tried without waiting.</summary>
    Task BackdateApprovalAsync(int requestId, int days, CancellationToken cancellationToken);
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
}
