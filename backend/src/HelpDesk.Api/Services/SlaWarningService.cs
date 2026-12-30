using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ISlaWarningService
{
    /// <summary>Warns the Assignee of every request that became at risk or overdue. Returns how many warnings were sent.</summary>
    Task<int> SendDueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The service level warnings: one email and one bell line to the Assignee when a request becomes at risk, and one more when it becomes
/// overdue. A request on hold has no due time, so it is never warned about while its clock is stopped. One that is already overdue when it
/// is first seen gets only the overdue warning. The warning is recorded before the message is queued, so a restart, a second instance or a
/// retry never sends it twice. A failure on one request is logged and the others still go out.
/// </summary>
public sealed class SlaWarningService(
    AppDbContext db,
    TimeProvider clock,
    IRequestNotifier notifier,
    ILogger<SlaWarningService> logger) : ISlaWarningService
{
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        var due = await db.Requests
            .AsNoTracking()
            .Where(request => (request.Status == RequestStatus.New || request.Status == RequestStatus.InProgress)
                && request.AssigneeId != null
                && request.Assignee!.IsActive
                && request.SlaAtRiskAt != null
                && request.SlaAtRiskAt <= now
                && request.SlaDueAt != null)
            .Where(request => !db.SlaWarnings.Any(warning => warning.RequestId == request.Id
                && warning.AssigneeId == request.AssigneeId
                && warning.TargetMinutes == request.SlaTargetMinutes
                && ((warning.Kind == SlaWarningKind.Overdue && request.SlaDueAt <= now)
                    || (warning.Kind == SlaWarningKind.AtRisk && request.SlaDueAt > now))))
            .OrderBy(request => request.SlaDueAt)
            .ThenBy(request => request.Id)
            .Select(request => new { request.Id, AssigneeId = request.AssigneeId!.Value, request.SlaTargetMinutes, DueAt = request.SlaDueAt!.Value })
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var request in due)
        {
            var kind = request.DueAt <= now ? SlaWarningKind.Overdue : SlaWarningKind.AtRisk;
            var warning = new SlaWarning
            {
                RequestId = request.Id,
                AssigneeId = request.AssigneeId,
                Kind = kind,
                TargetMinutes = request.SlaTargetMinutes,
                SentAt = now,
            };

            try
            {
                db.SlaWarnings.Add(warning);
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
            {
                // Warned by someone else a moment ago (the key is taken): nothing to send.
                logger.LogInformation(exception, "The {Kind} warning for request {RequestId} was already recorded", kind, request.Id);
                db.ChangeTracker.Clear();
                continue;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The {Kind} warning for request {RequestId} could not be recorded", kind, request.Id);
                db.ChangeTracker.Clear();
                continue;
            }

            try
            {
                await notifier.SlaWarningAsync(request.Id, request.AssigneeId, kind);
                sent++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The notifier does not throw, but one bad request must never stop the others.
                logger.LogError(exception, "The {Kind} warning for request {RequestId} could not be prepared", kind, request.Id);
            }
        }

        if (sent > 0)
        {
            logger.LogInformation("Sent {Count} service level warnings", sent);
        }

        return sent;
    }
}
