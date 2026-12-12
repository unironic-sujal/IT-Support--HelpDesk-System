using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IApprovalReminderService
{
    /// <summary>Sends the reminder for every approval that has waited too long. Returns how many were sent.</summary>
    Task<int> SendDueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The approval reminder (US-9.6): one email to the approver when a request has waited for 2 working days. The approval
/// is marked as reminded before the email is queued, so a restart, a second instance or a retry never sends it twice
/// (AC3). A failure on one approval is logged and the others still go out (AC4).
/// </summary>
public sealed class ApprovalReminderService(
    AppDbContext db,
    ISettingsService settings,
    TimeProvider clock,
    IRequestNotifier notifier,
    ILogger<ApprovalReminderService> logger) : IApprovalReminderService
{
    /// <summary>When the reminder is due for an approval that started at `requestedAt`.</summary>
    public static DateTimeOffset DueAt(DateTimeOffset requestedAt, ISettingsService settings) =>
        WorkingCalendar.AddWorkingDays(
            requestedAt,
            settings.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays),
            WorkingCalendar.Parse(settings.GetString(SettingKeys.CalendarWorkingDays)));

    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var afterDays = settings.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays);

        // Working days are never fewer than calendar days divided out, so this only narrows the rows to look at.
        var candidates = await db.RequestApprovals
            .Where(approval => approval.Decision == ApprovalDecision.Pending
                && approval.ReminderSentAt == null
                && approval.RequestedAt <= now.AddDays(-afterDays))
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var approval in candidates)
        {
            if (DueAt(approval.RequestedAt, settings) > now)
            {
                continue;
            }

            try
            {
                approval.ReminderSentAt = now;
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Decided or reminded by someone else a moment ago: nothing to send.
                db.Entry(approval).State = EntityState.Detached;
                continue;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The reminder for approval {ApprovalId} could not be recorded", approval.Id);
                db.Entry(approval).State = EntityState.Detached;
                continue;
            }

            try
            {
                await notifier.ApprovalReminderAsync(approval.RequestId, approval.Id);
                sent++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The notifier does not throw, but one bad approval must never stop the others.
                logger.LogError(exception, "The reminder email for approval {ApprovalId} could not be prepared", approval.Id);
            }
        }

        if (sent > 0)
        {
            logger.LogInformation("Sent {Count} approval reminder(s)", sent);
        }

        return sent;
    }
}
