using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface INotificationService
{
    Task<PagedResult<NotificationDto>> ListAsync(int userId, NotificationListQuery query, CancellationToken cancellationToken);

    Task<UnreadCountDto> GetUnreadCountAsync(int userId, CancellationToken cancellationToken);

    /// <summary>Marks one of the person's own lines as read. Someone else's line is "not found". Marking a read line again changes nothing.</summary>
    Task MarkReadAsync(int userId, long id, CancellationToken cancellationToken);

    Task<MarkAllReadResultDto> MarkAllReadAsync(int userId, CancellationToken cancellationToken);
}

/// <summary>The notification bell. Every call is about the signed-in person's own lines and nobody else's.</summary>
public sealed class NotificationService(AppDbContext db, TimeProvider clock) : INotificationService
{
    public async Task<PagedResult<NotificationDto>> ListAsync(int userId, NotificationListQuery query, CancellationToken cancellationToken)
    {
        var lines = db.Notifications.AsNoTracking().Where(notification => notification.UserId == userId);
        if (query.UnreadOnly)
        {
            lines = lines.Where(notification => notification.ReadAt == null);
        }

        var total = await lines.CountAsync(cancellationToken);
        var items = await lines
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(notification => new NotificationDto(
                notification.Id,
                notification.Type,
                notification.Title,
                notification.Body,
                notification.RequestId,
                notification.Reference,
                notification.RequestTitle,
                notification.CreatedAt,
                notification.ReadAt != null))
            .ToListAsync(cancellationToken);

        return new PagedResult<NotificationDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<UnreadCountDto> GetUnreadCountAsync(int userId, CancellationToken cancellationToken) =>
        new(await db.Notifications.AsNoTracking().CountAsync(notification => notification.UserId == userId && notification.ReadAt == null, cancellationToken));

    public async Task MarkReadAsync(int userId, long id, CancellationToken cancellationToken)
    {
        var notification = await db.Notifications.FirstOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken)
            ?? throw new NotFoundException("That notification was not found.");

        if (notification.ReadAt is null)
        {
            notification.ReadAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<MarkAllReadResultDto> MarkAllReadAsync(int userId, CancellationToken cancellationToken)
    {
        var unread = await db.Notifications.Where(notification => notification.UserId == userId && notification.ReadAt == null).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var notification in unread)
        {
            notification.ReadAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        return new MarkAllReadResultDto(unread.Count);
    }
}
