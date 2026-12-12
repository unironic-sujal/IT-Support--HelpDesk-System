using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>What waits for the signed-in user's decision. Everyone signed in can ask: it is empty unless something is theirs.</summary>
[ApiController]
[Route("api/approvals")]
[Authorize]
public sealed class ApprovalsController(IApprovalDecisionService approvals, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("pending")]
    [ProducesResponseType<IReadOnlyList<PendingApprovalDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PendingApprovalDto>>> GetPending(CancellationToken cancellationToken) =>
        Ok(await approvals.GetPendingAsync(currentUser.Id, currentUser.Role, cancellationToken));

    [HttpGet("summary")]
    [ProducesResponseType<ApprovalSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApprovalSummaryDto>> GetSummary(CancellationToken cancellationToken) =>
        Ok(await approvals.GetSummaryAsync(currentUser.Id, currentUser.Role, cancellationToken));
}
