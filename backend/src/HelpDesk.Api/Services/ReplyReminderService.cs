using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IReplyReminderService
{
    /// <summary>Sends the reminder for every request whose Requester has not answered in time. Returns how many were sent.</summary>
    Task<int> SendDueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The reply reminder: one email and one bell line to the Requester when support asked a question (a hold with the reason
/// Information) and has waited for the answer for 2 working days. A Requester who has already written on the request since the
/// hold began is not reminded, because support has the answer to read. The hold is recorded as reminded before the message is
/// queued, so a restart, a second instance or a retry never sends it twice. A failure on one request is logged and the others
/// still go out.
/// </summary>
public sealed class ReplyReminderService(
    AppDbContext db,
    ISettingsService settings,
    TimeProvider clock,
    IRequestNotifier notifier,
    ILogger<ReplyReminderService> logger) : IReplyReminderService
{
    /// <summary>When the reminder is due for a hold that began at `holdStartedAt`.</summary>
    public static DateTimeOffset DueAt(DateTimeOffset holdStartedAt, ISettingsService settings) =>
        WorkingCalendar.AddWorkingDays(
            holdStartedAt,
            settings.GetInt(SettingKeys.ReplyReminderAfterWorkingDays),
            WorkingCalendar.Parse(settings.GetString(SettingKeys.CalendarWorkingDays)));

    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var afterDays = settings.GetInt(SettingKeys.ReplyReminderAfterWorkingDays);

        var held = await db.Requests
            .AsNoTracking()
            .Where(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Information)
            .Select(request => new { request.Id, request.RequesterId, request.UpdatedAt })
            .ToListAsync(cancellationToken);
        if (held.Count == 0)
        {
            return 0;
        }

        // The hold began at the last status change of the request. A request with no recorded change falls back to its last update.
        var ids = held.Select(request => request.Id).ToList();
        var changes = (await db.RequestHistories
                .AsNoTracking()
                .Where(entry => ids.Contains(entry.RequestId) && entry.EventType == HistoryEventType.StatusChanged)
                .Select(entry => new { entry.RequestId, entry.CreatedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(entry => entry.RequestId)
            .ToDictionary(group => group.Key, group => group.Max(entry => entry.CreatedAt));

        var sent = 0;
        foreach (var request in held)
        {
            var holdStartedAt = changes.TryGetValue(request.Id, out var changedAt) ? changedAt : request.UpdatedAt;

            // Working days are never fewer than calendar days divided out, so this only narrows the rows to look at.
            if (holdStartedAt > now.AddDays(-afterDays) || DueAt(holdStartedAt, settings) > now)
            {
                continue;
            }

            try
            {
                var answered = await db.RequestComments.AnyAsync(
                    comment => comment.RequestId == request.Id
                        && comment.AuthorId == request.RequesterId
                        && !comment.IsInternal
                        && comment.CreatedAt >= holdStartedAt,
                    cancellationToken);
                var reminded = await db.ReplyReminders.AnyAsync(
                    reminder => reminder.RequestId == request.Id && reminder.HoldStartedAt == holdStartedAt,
                    cancellationToken);
                if (answered || reminded)
                {
                    continue;
                }

                db.ReplyReminders.Add(new ReplyReminder { RequestId = request.Id, HoldStartedAt = holdStartedAt, SentAt = now });
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
            {
                // Reminded by someone else a moment ago (the key is taken): nothing to send.
                logger.LogInformation(exception, "The reply reminder for request {RequestId} was already recorded", request.Id);
                db.ChangeTracker.Clear();
                continue;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The reply reminder for request {RequestId} could not be recorded", request.Id);
                db.ChangeTracker.Clear();
                continue;
            }

            try
            {
                await notifier.ReplyReminderAsync(request.Id);
                sent++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The notifier does not throw, but one bad request must never stop the others.
                logger.LogError(exception, "The reply reminder email for request {RequestId} could not be prepared", request.Id);
            }
        }

        if (sent > 0)
        {
            logger.LogInformation("Sent {Count} reply reminder(s)", sent);
        }

        return sent;
    }
}
