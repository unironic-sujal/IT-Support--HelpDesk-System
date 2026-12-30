using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

[ApiController]
[Route("api/requests")]
public sealed class RequestsController(
    IRequestService requests,
    IRequestWorkflowService workflow,
    IReassignAskService reassignAsks,
    ICommentService comments,
    IApprovalDecisionService approvals,
    IRatingService ratings,
    IAiInteractionLog aiInteractions,
    IAssigneeSuggestionService suggestions,
    IPrioritySuggestionService prioritySuggestions,
    IThreadAssistService threadAssist,
    ICurrentUser currentUser,
    ILogger<RequestsController> logger) : ControllerBase
{
    [HttpPost]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<RequestDetailDto>> Create([FromBody] CreateRequestDto dto, CancellationToken cancellationToken)
    {
        var created = await requests.CreateAsync(currentUser.Id, dto, cancellationToken);
        await CountUseAsync(dto.AssistantInteractionId, AiInteractionKind.Intake, created.Id, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    /// <summary>
    /// AI help that was followed (a draft raised as a request, a suggested Assignee given the request) is counted as used. The count
    /// is only for the dashboard, so a failure here is logged and never turns an action that was saved into an error.
    /// </summary>
    private async Task CountUseAsync(long? interactionId, AiInteractionKind kind, int requestId, CancellationToken cancellationToken)
    {
        if (interactionId is not { } id)
        {
            return;
        }

        try
        {
            await aiInteractions.MarkUsedAsync(id, currentUser.Id, kind, requestId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Counting the use of AI help ({Kind}) failed for request {RequestId}.", kind, requestId);
        }
    }

    [HttpGet("mine")]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType<PagedResult<RequestListItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<RequestListItemDto>>> GetMine([FromQuery] MyRequestsQuery query, CancellationToken cancellationToken) =>
        Ok(await requests.GetMineAsync(currentUser.Id, query, cancellationToken));

    [HttpGet("mine/summary")]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType<MyRequestsSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MyRequestsSummaryDto>> GetMineSummary(CancellationToken cancellationToken) =>
        Ok(await requests.GetMineSummaryAsync(currentUser.Id, cancellationToken));

    [HttpGet("assigned")]
    [Authorize(Roles = Roles.Assignee)]
    [ProducesResponseType<PagedResult<AssignedRequestItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AssignedRequestItemDto>>> GetAssigned([FromQuery] AssignedRequestsQuery query, CancellationToken cancellationToken) =>
        Ok(await requests.GetAssignedAsync(currentUser.Id, query, cancellationToken));

    [HttpGet("assigned/summary")]
    [Authorize(Roles = Roles.Assignee)]
    [ProducesResponseType<AssignedSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AssignedSummaryDto>> GetAssignedSummary(CancellationToken cancellationToken) =>
        Ok(await requests.GetAssignedSummaryAsync(currentUser.Id, cancellationToken));

    [HttpGet("all")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<PagedResult<AllRequestItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AllRequestItemDto>>> GetAll([FromQuery] AllRequestsQuery query, CancellationToken cancellationToken) =>
        Ok(await requests.GetAllAsync(query, cancellationToken));

    [HttpGet("all/summary")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<AllRequestsSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AllRequestsSummaryDto>> GetAllSummary(CancellationToken cancellationToken) =>
        Ok(await requests.GetAllSummaryAsync(cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> GetById(int id, CancellationToken cancellationToken) =>
        Ok(await requests.GetByIdAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    [HttpGet("{id:int}/history")]
    [ProducesResponseType<IReadOnlyList<HistoryEntryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<HistoryEntryDto>>> GetHistory(int id, CancellationToken cancellationToken) =>
        Ok(await requests.GetHistoryAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    [HttpPost("{id:int}/status")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> ChangeStatus(int id, [FromBody] ChangeStatusDto dto, CancellationToken cancellationToken) =>
        Ok(await workflow.ChangeStatusAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpPost("{id:int}/reopen")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> Reopen(int id, [FromBody] ReopenRequestDto dto, CancellationToken cancellationToken) =>
        Ok(await workflow.ReopenAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpPut("{id:int}/rating")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> Rate(int id, [FromBody] RateRequestDto dto, CancellationToken cancellationToken) =>
        Ok(await ratings.RateAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpPost("{id:int}/priority")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> ChangePriority(int id, [FromBody] ChangePriorityDto dto, CancellationToken cancellationToken)
    {
        var changed = await workflow.ChangePriorityAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken);
        await CountUseAsync(dto.SuggestionInteractionId, AiInteractionKind.PrioritySuggestion, id, cancellationToken);
        return Ok(changed);
    }

    /// <summary>The priority the help desk's rules recommend for this request, with the reasons. Assignee or Admin only. Nothing is changed.</summary>
    [HttpGet("{id:int}/priority-suggestion")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<PrioritySuggestionDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PrioritySuggestionDto>> GetPrioritySuggestion(int id, CancellationToken cancellationToken) =>
        Ok(await prioritySuggestions.SuggestAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    [HttpPost("{id:int}/assign")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> Assign(int id, [FromBody] AssignRequestDto dto, CancellationToken cancellationToken)
    {
        var assigned = await workflow.AssignAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken);
        await CountUseAsync(dto.SuggestionInteractionId, AiInteractionKind.AssigneeSuggestion, id, cancellationToken);
        return Ok(assigned);
    }

    /// <summary>The Assignee asks the Admins to give this request to someone else. Nothing is assigned: that stays with an Admin.</summary>
    [HttpPost("{id:int}/reassign-ask")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> AskReassign(int id, [FromBody] ReassignAskDto dto, CancellationToken cancellationToken) =>
        Ok(await reassignAsks.AskAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpPost("{id:int}/reassign-ask/withdraw")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> WithdrawReassignAsk(int id, [FromBody] WithdrawReassignAskDto dto, CancellationToken cancellationToken) =>
        Ok(await reassignAsks.WithdrawAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    /// <summary>An Admin leaves the request with its Assignee and says why.</summary>
    [HttpPost("{id:int}/reassign-ask/decline")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> DeclineReassignAsk(int id, [FromBody] ReassignAskDto dto, CancellationToken cancellationToken) =>
        Ok(await reassignAsks.DeclineAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    /// <summary>The Assignees ranked for this request, with the pick and a reason for each of the first few. Admin only. Nothing is assigned.</summary>
    [HttpGet("{id:int}/assignee-suggestions")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<AssigneeSuggestionsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AssigneeSuggestionsDto>> GetAssigneeSuggestions(int id, CancellationToken cancellationToken) =>
        Ok(await suggestions.SuggestAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    [HttpPost("{id:int}/approve")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> Approve(int id, [FromBody] ApproveRequestDto dto, CancellationToken cancellationToken) =>
        Ok(await approvals.ApproveAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpPost("{id:int}/reject")]
    [ProducesResponseType<RequestDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestDetailDto>> Reject(int id, [FromBody] RejectRequestDto dto, CancellationToken cancellationToken) =>
        Ok(await approvals.RejectAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken));

    [HttpGet("{id:int}/comments")]
    [ProducesResponseType<IReadOnlyList<CommentDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CommentDto>>> GetComments(int id, CancellationToken cancellationToken) =>
        Ok(await comments.ListAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    [HttpPost("{id:int}/comments")]
    [ProducesResponseType<CommentDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<CommentDto>> AddComment(int id, [FromBody] AddCommentDto dto, CancellationToken cancellationToken)
    {
        var created = await comments.AddAsync(currentUser.Id, currentUser.Role, id, dto, cancellationToken);

        // Only a public reply counts as the use of a draft: an internal note is never one.
        if (!dto.IsInternal)
        {
            await CountUseAsync(dto.DraftInteractionId, AiInteractionKind.ReplyDraft, id, cancellationToken);
        }

        return CreatedAtAction(nameof(GetComments), new { id }, created);
    }

    /// <summary>A short summary of the conversation, internal notes included. Assignee or Admin only. Nothing is changed.</summary>
    [HttpGet("{id:int}/catch-up")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<CatchUpDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CatchUpDto>> GetCatchUp(int id, CancellationToken cancellationToken) =>
        Ok(await threadAssist.CatchUpAsync(currentUser.Id, currentUser.Role, id, cancellationToken));

    /// <summary>A draft of a public reply to the Requester, written from the public conversation only. Assignee or Admin only. Nothing is sent.</summary>
    [HttpPost("{id:int}/reply-draft")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<ReplyDraftAnswerDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReplyDraftAnswerDto>> DraftReply(int id, [FromBody] ReplyDraftDto dto, CancellationToken cancellationToken) =>
        Ok(await threadAssist.DraftReplyAsync(currentUser.Id, currentUser.Role, id, dto.Hint, cancellationToken));
}
