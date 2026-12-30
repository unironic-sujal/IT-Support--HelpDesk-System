using HelpDesk.Api.Common.Dev;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[ApiController]
[AllowAnonymous]
[TestEndpointsOnly]
[Route("api/test")]
public sealed class TestController(
    ITestResetService reset,
    ITestToolsService tools,
    IApprovalReminderService reminders,
    IReplyReminderService replyReminders,
    ISlaWarningService slaWarnings) : ControllerBase
{
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(CancellationToken cancellationToken)
    {
        await reset.ResetAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Makes the waiting approval of a request `days` days older.</summary>
    [HttpPost("requests/{requestId:int}/backdate-approval")]
    public async Task<IActionResult> BackdateApproval(int requestId, [FromQuery] int days, CancellationToken cancellationToken)
    {
        await tools.BackdateApprovalAsync(requestId, days, cancellationToken);
        return NoContent();
    }

    /// <summary>Makes the hold of a request that waits for the Requester's answer `days` days older.</summary>
    [HttpPost("requests/{requestId:int}/backdate-hold")]
    public async Task<IActionResult> BackdateHold(int requestId, [FromQuery] int days, CancellationToken cancellationToken)
    {
        await tools.BackdateHoldAsync(requestId, days, cancellationToken);
        return NoContent();
    }

    /// <summary>Makes the running service level clock of a request `minutes` minutes older.</summary>
    [HttpPost("requests/{requestId:int}/backdate-sla")]
    public async Task<IActionResult> BackdateSla(int requestId, [FromQuery] int minutes, CancellationToken cancellationToken)
    {
        await tools.BackdateSlaAsync(requestId, minutes, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Runs the reminder checks now, as the background worker does. `sent` is the number of approval reminders,
    /// `replySent` the number of reply reminders and `slaSent` the number of service level warnings.
    /// </summary>
    [HttpPost("reminders/run")]
    public async Task<IActionResult> RunReminders(CancellationToken cancellationToken) =>
        Ok(new
        {
            sent = await reminders.SendDueAsync(cancellationToken),
            replySent = await replyReminders.SendDueAsync(cancellationToken),
            slaSent = await slaWarnings.SendDueAsync(cancellationToken),
        });
}
