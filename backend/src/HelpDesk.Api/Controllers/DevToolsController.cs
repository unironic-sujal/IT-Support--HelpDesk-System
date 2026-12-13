using HelpDesk.Api.Common.Dev;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

[AllowAnonymous]
[ApiController]
[DevEndpointsOnly]
[EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
[Route("api/dev")]
public sealed class DevToolsController(IEmailService email, IAiService ai, ILogger<DevToolsController> logger) : ControllerBase
{
    [HttpPost("test-email")]
    public async Task<IActionResult> SendTestEmail([FromBody] TestEmailRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await email.SendAsync(
                new EmailMessage(
                    request.To,
                    "HelpDesk test email",
                    "<p>The HelpDesk API can reach smtp4dev.</p>",
                    "The HelpDesk API can reach smtp4dev."),
                cancellationToken);

            return Accepted();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Test email failed ({ExceptionType})", exception.GetType().Name);
            return Problem(
                title: "Email could not be sent",
                detail: "The mail server did not accept the message.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    [HttpPost("ai-summary")]
    public async Task<ActionResult<AiResult<string>>> Summarize([FromBody] AiTextRequest request, CancellationToken cancellationToken) =>
        Ok(await ai.SummarizeAsync(request.Text, 2, null, cancellationToken));

    [HttpPost("ai-check")]
    public async Task<ActionResult<AiResult<ReasonCheck>>> Check([FromBody] AiTextRequest request, CancellationToken cancellationToken) =>
        Ok(await ai.CheckReasonAsync(request.Text, null, cancellationToken));
}
