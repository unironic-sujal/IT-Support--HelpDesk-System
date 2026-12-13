using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

/// <summary>AI help for the signed-in user. The AI is only ever called from here and from the services, never from the browser (US-11.1 AC1).</summary>
[ApiController]
[Route("api/ai")]
public sealed class AiController(IAiAssistService assist) : ControllerBase
{
    [HttpPost("check-reason")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<ReasonCheckDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReasonCheckDto>> CheckReason([FromBody] CheckReasonDto dto, CancellationToken cancellationToken) =>
        Ok(await assist.CheckReasonAsync(dto, cancellationToken));
}
