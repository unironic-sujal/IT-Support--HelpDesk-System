using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IAssigneeSuggestionService
{
    /// <summary>
    /// Ranks the Assignees for a request, for an Admin who is about to assign it. Nothing is assigned: the Admin uses the normal
    /// assign action. Order of refusal is the same as for assigning: 404 outside the person's view, 403 for any role but Admin,
    /// 409 for a resolved request.
    /// </summary>
    Task<AssigneeSuggestionsDto> SuggestAsync(int actorId, string role, int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// The ranking is plain rules, so it can be explained and tested: among the Assignees who are available and linked to the
/// sub-category, the one with the fewest open requests comes first, then the fewest overdue, the most similar requests resolved
/// lately, the better ratings (once there are enough of them) and whoever was given work least recently. Anyone who cannot take the
/// request, or who asked to have it taken off them before, follows, marked as such, and is never the pick. The AI sees only counts, labelled "Candidate A", and only words the reasons.
/// </summary>
public sealed class AssigneeSuggestionService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, TimeProvider clock) : IAssigneeSuggestionService
{
    public const int WindowDays = 90;
    public const int MinimumRatings = 3;
    public const int ReasonCount = 3;
    public const string BasicLabel = "Basic suggestion";
    public const string AiLabel = "AI suggestion";

    private sealed record Row(
        int Id,
        string Name,
        bool IsAvailable,
        bool Linked,
        int Open,
        int Overdue,
        int ResolvedSimilar,
        int RatingCount,
        int RatingSum,
        DateTimeOffset? LastAssignedAt)
    {
        public bool IsCurrent { get; init; }

        public bool HandedBack { get; init; }

        public bool CanTake => IsAvailable && Linked && !HandedBack;

        public double? Average => RatingCount >= MinimumRatings ? Math.Round((double)RatingSum / RatingCount, 1) : null;
    }

    public async Task<AssigneeSuggestionsDto> SuggestAsync(int actorId, string role, int requestId, CancellationToken cancellationToken)
    {
        if (!features.AssigneeSuggestionEnabled)
        {
            throw new NotFoundException("Assignee suggestions are not available.");
        }

        var request = await db.Requests
            .AsNoTracking()
            .Where(item => item.Id == requestId)
            .Select(item => new
            {
                item.RequesterId,
                item.AssigneeId,
                item.Status,
                item.SubCategoryId,
                SubCategory = item.SubCategory!.Name,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, actorId, role, await db.IsApproverAsync(requestId, actorId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (role != Roles.Admin)
        {
            throw new ForbiddenException("Only an Admin can assign a request.");
        }

        if (request.Status == RequestStatus.Resolved)
        {
            throw new ConflictException("A resolved request cannot be assigned. Reopen it first.");
        }

        var now = clock.GetUtcNow();
        var since = now.AddDays(-WindowDays);
        var subCategoryId = request.SubCategoryId;

        var loaded = await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(item => item.Id == userRole.RoleId && item.Name == Roles.Assignee)))
            .Select(user => new
            {
                user.Id,
                user.FullName,
                user.IsAvailable,
                user.LastAssignedAt,
                Linked = db.AssigneeSubCategories.Any(link => link.AssigneeId == user.Id && link.SubCategoryId == subCategoryId),
                Open = db.Requests.Count(item => item.AssigneeId == user.Id && item.Status != RequestStatus.Resolved),
                Overdue = db.Requests.Count(item => item.AssigneeId == user.Id && item.Status != RequestStatus.Resolved && item.SlaDueAt != null && item.SlaDueAt < now),
                ResolvedSimilar = db.Requests.Count(item => item.AssigneeId == user.Id
                    && item.SubCategoryId == subCategoryId
                    && item.Status == RequestStatus.Resolved
                    && item.ResolutionType == ResolutionType.Completed
                    && item.ResolvedAt != null
                    && item.ResolvedAt >= since),
                RatingCount = db.RequestRatings.Count(rating => rating.Request!.AssigneeId == user.Id),
                RatingSum = db.RequestRatings.Where(rating => rating.Request!.AssigneeId == user.Id).Sum(rating => (int?)rating.Score) ?? 0,
            })
            .ToListAsync(cancellationToken);

        // Someone who had this request and asked for it to go to someone else would only ask again.
        var handedBack = await db.ReassignAsks
            .AsNoTracking()
            .Where(ask => ask.RequestId == requestId && ask.Outcome == ReassignAskOutcome.Reassigned)
            .Select(ask => ask.AskedById)
            .ToListAsync(cancellationToken);

        var rows = loaded
            .Select(item => new Row(item.Id, item.FullName, item.IsAvailable, item.Linked, item.Open, item.Overdue, item.ResolvedSimilar, item.RatingCount, item.RatingSum, item.LastAssignedAt)
            {
                IsCurrent = item.Id == request.AssigneeId,
                HandedBack = item.Id != request.AssigneeId && handedBack.Contains(item.Id),
            })
            .OrderByDescending(row => row.CanTake)
            .ThenBy(row => row.Open)
            .ThenBy(row => row.Overdue)
            .ThenByDescending(row => row.ResolvedSimilar)
            .ThenByDescending(row => row.Average ?? -1)
            .ThenBy(row => row.LastAssignedAt ?? DateTimeOffset.MinValue)
            .ThenBy(row => row.Id)
            .ToList();

        var pick = rows.FirstOrDefault(row => row.CanTake && !row.IsCurrent);
        var reasons = new Dictionary<int, string>();
        var source = "basic";
        long? interactionId = null;

        if (pick is not null)
        {
            // The pick first, then the next best who could also take it. Never the person who already holds the request.
            var wording = rows.Where(row => row.CanTake && !row.IsCurrent).Take(ReasonCount).ToList();
            var facts = wording.Select((row, index) => new AssigneeFacts($"Candidate {(char)('A' + index)}", row.Open, row.Overdue, row.ResolvedSimilar, row.Average, row == pick)).ToList();
            var result = await ai.ExplainAssigneeChoiceAsync(new AssigneeExplainRequest(request.SubCategory, WindowDays, facts), cancellationToken);

            var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
            source = isBasic ? "basic" : "ai";
            for (var index = 0; index < wording.Count; index++)
            {
                reasons[wording[index].Id] = result.Value[index];
            }

            interactionId = await log.ShownAsync(AiInteractionKind.AssigneeSuggestion, actorId, result.Source, isBasic, requestId, cancellationToken);
        }

        var candidates = rows
            .Select((row, index) => new AssigneeSuggestionDto(
                row.Id,
                row.Name,
                index + 1,
                row == pick,
                row.IsCurrent,
                row.IsAvailable,
                row.Linked,
                row.Open,
                row.Overdue,
                row.ResolvedSimilar,
                row.RatingCount,
                row.Average,
                reasons.GetValueOrDefault(row.Id),
                row.HandedBack))
            .ToList();

        return new AssigneeSuggestionsDto(
            candidates,
            pick?.Id,
            source,
            source == "ai" ? AiLabel : BasicLabel,
            interactionId,
            WindowDays,
            pick is null ? NobodyNote(request.SubCategory, rows) : null);
    }

    /// <summary>Why there is no pick, and what the Admin can do about it.</summary>
    private static string NobodyNote(string subCategory, List<Row> rows)
    {
        var note = $"Nobody else is available and linked to {subCategory}.";
        var others = rows.Where(row => row.Linked && !row.IsCurrent).ToList();
        if (others.Count == 0)
        {
            return $"{note} Choose someone from the list, or link another Assignee to it on the Assignee Routing page.";
        }

        return others.Any(row => row.HandedBack && row.IsAvailable)
            ? $"{note} Whoever could take it asked before to have this request taken off them. You can still choose anyone from the list."
            : $"{note} The others who are linked to it are marked unavailable. You can still choose anyone from the list, for example to cover absence.";
    }
}
