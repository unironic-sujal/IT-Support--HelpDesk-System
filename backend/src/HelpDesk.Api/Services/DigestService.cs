using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IDigestService
{
    /// <summary>
    /// A written digest of the last 7 or 30 days for an Admin. The numbers come from grouped queries and are the only figures the
    /// digest may use. Nothing is changed. 404 when the digest is switched off.
    /// </summary>
    Task<DigestDto> GetAsync(int actorId, int days, CancellationToken cancellationToken);
}

/// <summary>
/// The code works out the numbers and the model only words them: it is given the numbers, and the comments Requesters left with their
/// ratings when there are enough of them, redacted. An answer with a number that is not among the given ones, a name or a placeholder
/// is not used, and the rule-based digest takes its place. The digest speaks of the team and the work, never of a person, so it holds
/// no workload per person and no ranking.
/// </summary>
public sealed class DigestService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, TimeProvider clock) : IDigestService
{
    public static readonly IReadOnlyList<int> Windows = [7, 30];

    public const int TopSubCategories = 3;

    public async Task<DigestDto> GetAsync(int actorId, int days, CancellationToken cancellationToken)
    {
        if (!features.DigestEnabled)
        {
            throw new NotFoundException("The digest is not available.");
        }

        var now = clock.GetUtcNow();
        var facts = await FactsAsync(days, now, cancellationToken);
        var (comments, people) = await CommentsAsync(now.AddDays(-days), cancellationToken);

        // With nothing to read there is nothing to ask a model, so the free allowance is not spent on an empty period.
        var result = facts.HasActivity
            ? await ai.DigestAsync(new DigestRequest(facts, comments, people), cancellationToken)
            : new AiResult<DigestAnswer>(DigestTemplates.Build(facts), true, RuleBasedAiProvider.Name);

        var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        var interactionId = await log.ShownAsync(AiInteractionKind.Digest, actorId, result.Source, isBasic, null, cancellationToken);

        return new DigestDto(
            days,
            now,
            result.Value.Headline,
            result.Value.Highlights,
            result.Value.Watch,
            result.Value.Themes,
            facts.Rows().Select(row => new DigestNumberDto(row.Label, row.Value)).ToList(),
            isBasic ? "basic" : "ai",
            isBasic ? "Basic digest" : "AI digest",
            interactionId);
    }

    private async Task<DigestFacts> FactsAsync(int days, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-days);
        var before = now.AddDays(-2 * days);

        var created = await db.Requests.AsNoTracking().CountAsync(request => request.CreatedAt >= since && request.CreatedAt <= now, cancellationToken);
        var previousCreated = await db.Requests.AsNoTracking().CountAsync(request => request.CreatedAt >= before && request.CreatedAt < since, cancellationToken);

        // Two periods of resolved requests in one query, split here: the count and the average time of each.
        var resolvedRows = await db.Requests.AsNoTracking()
            .Where(request => request.ResolvedAt != null && request.ResolvedAt >= before && request.ResolvedAt <= now)
            .Select(request => new { request.CreatedAt, ResolvedAt = request.ResolvedAt!.Value })
            .ToListAsync(cancellationToken);
        var current = resolvedRows.Where(row => row.ResolvedAt >= since).Select(row => (row.CreatedAt, row.ResolvedAt)).ToList();
        var previous = resolvedRows.Where(row => row.ResolvedAt < since).Select(row => (row.CreatedAt, row.ResolvedAt)).ToList();

        var queue = await AdminQueue.CountAsync(db, now, [], cancellationToken);
        var openOutages = await db.Requests.AsNoTracking().CountAsync(request => request.SubCategory!.IsOutage && request.Status != RequestStatus.Resolved, cancellationToken);

        var busiest = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= since && request.CreatedAt <= now)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { SubCategoryId = group.Key, Count = group.Count() })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.SubCategoryId)
            .Take(TopSubCategories)
            .ToListAsync(cancellationToken);
        var ids = busiest.Select(row => row.SubCategoryId).ToList();
        var names = await db.SubCategories.AsNoTracking().Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.Name, cancellationToken);
        var earlier = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= before && request.CreatedAt < since && ids.Contains(request.SubCategoryId))
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { SubCategoryId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.SubCategoryId, row => row.Count, cancellationToken);

        var scores = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= since && rating.RatedAt <= now)
            .Select(rating => (int)rating.Score)
            .ToListAsync(cancellationToken);

        return new DigestFacts(
            days,
            created,
            previousCreated,
            current.Count,
            queue.Open,
            queue.Overdue,
            queue.AtRisk,
            openOutages,
            Average(current),
            Average(previous),
            busiest.Select(row => new DigestSubCategoryFact(names[row.SubCategoryId], row.Count, earlier.GetValueOrDefault(row.SubCategoryId))).ToList(),
            scores.Count == 0 ? null : Math.Round(scores.Average(), 1),
            scores.Count,
            scores.Count(score => score <= DigestFacts.LowScore));
    }

    /// <summary>
    /// The newest comments of the period, redacted, and the names in the directory. The comments are given only when there are enough
    /// to see a pattern. The names are never sent to a model; they are used to check the answer.
    /// </summary>
    private async Task<(IReadOnlyList<string> Comments, IReadOnlyList<string> People)> CommentsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var people = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);
        var raw = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= since && rating.Comment != null && rating.Comment != string.Empty)
            .OrderByDescending(rating => rating.RatedAt)
            .ThenByDescending(rating => rating.RequestId)
            .Select(rating => rating.Comment!)
            .Take(DigestChecks.MaximumComments)
            .ToListAsync(cancellationToken);

        var session = new AiRedactionSession(people);
        var comments = raw.Select(comment => session.Redact(comment, 500)).Where(comment => comment.Length > 0).ToList();
        return (comments.Count >= DigestChecks.MinimumComments ? comments : [], people);
    }

    private static int? Average(IReadOnlyCollection<(DateTimeOffset Created, DateTimeOffset Resolved)> items) =>
        items.Count == 0 ? null : (int)Math.Round(items.Average(item => (item.Resolved - item.Created).TotalMinutes));
}
