using HelpDesk.Api.Common.Dev;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[ApiController]
[AllowAnonymous]
[TestEndpointsOnly]
[Route("api/test")]
public sealed class TestController(ITestResetService reset, ITestToolsService tools, IApprovalReminderService reminders) : ControllerBase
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

    /// <summary>Runs the approval reminder check now, as the background worker does, and says how many were sent.</summary>
    [HttpPost("reminders/run")]
    public async Task<IActionResult> RunReminders(CancellationToken cancellationToken) =>
        Ok(new { sent = await reminders.SendDueAsync(cancellationToken) });
}
