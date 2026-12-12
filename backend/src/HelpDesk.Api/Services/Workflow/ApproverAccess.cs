using HelpDesk.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services.Workflow;

public static class ApproverAccess
{
    /// <summary>True when this user is the approver recorded on any approval of the request, decided or not.</summary>
    public static Task<bool> IsApproverAsync(this AppDbContext db, int requestId, int userId, CancellationToken cancellationToken) =>
        db.RequestApprovals.AsNoTracking().AnyAsync(approval => approval.RequestId == requestId && approval.ApproverId == userId, cancellationToken);
}
