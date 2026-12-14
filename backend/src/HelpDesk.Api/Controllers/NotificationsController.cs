using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>The notification bell of whoever is signed in. Nobody can read or change another person's notifications.</summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(INotificationService notifications, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<NotificationDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<NotificationDto>>> List([FromQuery] NotificationListQuery query, CancellationToken cancellationToken) =>
        Ok(await notifications.ListAsync(currentUser.Id, query, cancellationToken));

    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadCountDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UnreadCountDto>> UnreadCount(CancellationToken cancellationToken) =>
        Ok(await notifications.GetUnreadCountAsync(currentUser.Id, cancellationToken));

    [HttpPost("{id:long}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> MarkRead(long id, CancellationToken cancellationToken)
    {
        await notifications.MarkReadAsync(currentUser.Id, id, cancellationToken);
        return NoContent();
    }

    [HttpPost("read-all")]
    [ProducesResponseType<MarkAllReadResultDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MarkAllReadResultDto>> MarkAllRead(CancellationToken cancellationToken) =>
        Ok(await notifications.MarkAllReadAsync(currentUser.Id, cancellationToken));
}
