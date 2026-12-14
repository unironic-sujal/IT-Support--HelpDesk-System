using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

/// <summary>AI help for the signed-in user. The AI is only ever called from here and from the services, never from the browser (US-11.1 AC1).</summary>
[ApiController]
[Route("api/ai")]
public sealed class AiController(IAiAssistService assist, IIntakeService intake, ICurrentUser currentUser) : ControllerBase
{
    [HttpPost("check-reason")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<ReasonCheckDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReasonCheckDto>> CheckReason([FromBody] CheckReasonDto dto, CancellationToken cancellationToken) =>
        Ok(await assist.CheckReasonAsync(dto, cancellationToken));

    /// <summary>One turn of the intake chat: a draft request and the next question. Nothing is saved; the Requester raises the request in the form.</summary>
    [HttpPost("intake")]
    [Authorize(Roles = Roles.Requester)]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<IntakeAnswerDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IntakeAnswerDto>> Intake([FromBody] IntakeDto dto, CancellationToken cancellationToken) =>
        Ok(await intake.AnswerAsync(currentUser.Id, dto, cancellationToken));
}
