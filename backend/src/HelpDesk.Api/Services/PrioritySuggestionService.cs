using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IPrioritySuggestionService
{
    /// <summary>
    /// A recommended priority for an Assignee or an Admin who is looking at a request (US-11.5). Nothing is changed: the person uses
    /// the normal priority change, with a reason, and every rule of it still applies. Order of refusal is the same as for changing the
    /// priority: 404 outside the person's view, 403 for a Requester, 409 for a resolved request.
    /// </summary>
    Task<PrioritySuggestionDto> SuggestAsync(int actorId, string role, int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// The model reads what the request and the Requester's later messages say about urgency and answers four yes or no questions.
/// <see cref="PrioritySuggestionRules"/> turns the answers, the sub-category and the number of similar open requests into the
/// recommendation. The model sees redacted text only, never an internal note, and never chooses a priority.
/// </summary>
public sealed class PrioritySuggestionService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, TimeProvider clock) : IPrioritySuggestionService
{
    public const int RequesterMessages = 3;

    public async Task<PrioritySuggestionDto> SuggestAsync(int actorId, string role, int requestId, CancellationToken cancellationToken)
    {
        if (!features.WorkbenchEnabled)
        {
            throw new NotFoundException("Priority suggestions are not available.");
        }

        var request = await db.Requests
            .AsNoTracking()
            .Where(item => item.Id == requestId)
            .Select(item => new
            {
                item.RequesterId,
                item.AssigneeId,
                item.Status,
                item.Priority,
                item.Title,
                item.Description,
                item.SubCategoryId,
                item.CreatedAt,
                SubCategory = item.SubCategory!.Name,
                item.SubCategory.DefaultPriority,
                item.SubCategory.MinimumPriority,
                item.SubCategory.RequiresApproval,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, actorId, role, await db.IsApproverAsync(requestId, actorId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (!RequestPermissions.IsStaff(role))
        {
            throw new ForbiddenException("Only an Assignee or an Admin can change the priority.");
        }

        if (request.Status == RequestStatus.Resolved)
        {
            throw new ConflictException("The priority of a resolved request cannot be changed. Reopen it first.");
        }

        // Only what the Requester wrote. An internal note is staff talk and has no reason to leave the API.
        var messages = await db.RequestComments
            .AsNoTracking()
            .Where(comment => comment.RequestId == requestId && !comment.IsInternal && comment.AuthorId == request.RequesterId)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new { comment.Body, comment.Kind, comment.HoldReason })
            .Take(RequesterMessages)
            .ToListAsync(cancellationToken);

        var names = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);
        var session = new AiRedactionSession(names);
        var text = string.Join(
            '\n',
            new[] { $"Title: {session.Redact(request.Title, 150)}", $"Description: {session.Redact(request.Description, 2000)}" }
                .Concat(messages.AsEnumerable().Reverse().Select(message =>
                    $"{UrgencyKeywords.LaterMessage}{(AiWords.About(message.Kind, message.HoldReason) is { } about ? $" ({about})" : string.Empty)}: {session.Redact(message.Body, 500).Replace('\n', ' ')}")));

        var now = clock.GetUtcNow();
        var since = now.AddHours(-PrioritySuggestionRules.ClusterWindowHours);

        // Many requests at once look like one fault. That says nothing about a request raised long before them, or about requests for
        // access, which people ask for on their own (they are the ones that need an approval).
        var otherOpen = request.CreatedAt < since || request.RequiresApproval
            ? 0
            : await db.Requests
                .AsNoTracking()
                .CountAsync(
                    item => item.Id != requestId && item.SubCategoryId == request.SubCategoryId && item.Status != RequestStatus.Resolved && item.CreatedAt >= since,
                    cancellationToken);

        var result = await ai.ReadUrgencyAsync(new UrgencyRequest(text, request.SubCategory), cancellationToken);
        var advice = PrioritySuggestionRules.Advise(request.Priority, request.DefaultPriority, request.MinimumPriority, result.Value, otherOpen);

        if (advice is null)
        {
            return new PrioritySuggestionDto(request.Priority, null, [], null, null, null, "Nothing in the request suggests a different priority.");
        }

        var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        var interactionId = await log.ShownAsync(AiInteractionKind.PrioritySuggestion, actorId, result.Source, isBasic, requestId, cancellationToken);

        return new PrioritySuggestionDto(
            request.Priority,
            advice.Target,
            [$"{request.SubCategory} requests start at {request.DefaultPriority} priority.", .. advice.Reasons],
            isBasic ? "basic" : "ai",
            isBasic ? AssigneeSuggestionService.BasicLabel : AssigneeSuggestionService.AiLabel,
            interactionId,
            null);
    }
}
