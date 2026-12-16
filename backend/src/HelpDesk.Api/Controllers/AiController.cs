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
public sealed class AiController(IAiAssistService assist, IIntakeService intake, IAssistantService assistant, IRequesterAssistantService requesterAssistant, IAdminAssistantService adminAssistant, IAiFeatures features, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>Which AI features are on. The screens read it once and hide an entry point that would only answer 404.</summary>
    [HttpGet("features")]
    [ProducesResponseType<AiFeaturesDto>(StatusCodes.Status200OK)]
    public ActionResult<AiFeaturesDto> Features() => Ok(new AiFeaturesDto(features.IntakeEnabled, features.AssigneeSuggestionEnabled, features.WorkbenchEnabled, features.DigestEnabled, features.AssistantEnabled, features.RequesterAssistantEnabled, features.AdminAssistantEnabled));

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

    /// <summary>
    /// One turn of the Assignee's assistant: an answer about their own queue. It only reads, and only the signed-in Assignee's own
    /// requests. Nothing is saved but a count that help was shown.
    /// </summary>
    [HttpPost("assistant")]
    [Authorize(Roles = Roles.Assignee)]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<AssistantAnswerDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AssistantAnswerDto>> Assistant([FromBody] AssistantAskDto dto, CancellationToken cancellationToken) =>
        Ok(await assistant.AskAsync(currentUser.Id, dto, cancellationToken));

    /// <summary>
    /// One turn of the Requester's assistant: an answer about their own requests, the approvals waiting for their decision when they are
    /// someone's manager, and how the help desk works. It only reads, never shows an internal note and never raises a request. Nothing is
    /// saved but a count that help was shown.
    /// </summary>
    [HttpPost("requester-assistant")]
    [Authorize(Roles = Roles.Requester)]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<AssistantAnswerDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AssistantAnswerDto>> RequesterAssistant([FromBody] AssistantAskDto dto, CancellationToken cancellationToken) =>
        Ok(await requesterAssistant.AskAsync(currentUser.Id, dto, cancellationToken));

    /// <summary>
    /// One turn of the Admin's assistant: an answer about the whole help desk (requests, people, workload, routing, approvals, reports, the
    /// audit log, the catalogue and the settings) and the screens worth opening. It only reads and never changes anything. Nothing is saved
    /// but a count that help was shown.
    /// </summary>
    [HttpPost("admin-assistant")]
    [Authorize(Roles = Roles.Admin)]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<AdminAssistantAnswerDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminAssistantAnswerDto>> AdminAssistant([FromBody] AssistantAskDto dto, CancellationToken cancellationToken) =>
        Ok(await adminAssistant.AskAsync(currentUser.Id, dto, cancellationToken));

    /// <summary>What needs the Admin's attention right now, found by the help desk's own rules (no model is called).</summary>
    [HttpGet("admin-assistant/attention")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<IReadOnlyList<AdminAttentionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminAttentionDto>>> AdminAttention([FromQuery] int utcOffsetMinutes, CancellationToken cancellationToken) =>
        Ok(await adminAssistant.AttentionAsync(utcOffsetMinutes, cancellationToken));
}
