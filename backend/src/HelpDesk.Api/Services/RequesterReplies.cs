using System.Linq.Expressions;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Services;

/// <summary>
/// Tells whose turn it is on a request support put on hold to ask the Requester something. Going on hold for information always writes the
/// question as a comment, so whoever wrote the last message the Requester can see decides it. A later message from support hands the turn
/// back, and an internal note changes nothing. The status never changes by itself (US-10.2 AC2).
/// </summary>
public static class RequesterReplies
{
    /// <summary>The Requester has answered: support can go on.</summary>
    public static Expression<Func<Request, bool>> HasReplied(AppDbContext db) => request =>
        request.Status == RequestStatus.BlockedWaitingForApproval
        && request.HoldReason == HoldReason.Information
        && db.RequestComments
            .Where(comment => comment.RequestId == request.Id && !comment.IsInternal)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => (int?)comment.AuthorId)
            .FirstOrDefault() == request.RequesterId;

    /// <summary>The other half: support asked and the Requester has not answered yet.</summary>
    public static Expression<Func<Request, bool>> IsAwaited(AppDbContext db) => request =>
        request.Status == RequestStatus.BlockedWaitingForApproval
        && request.HoldReason == HoldReason.Information
        && db.RequestComments
            .Where(comment => comment.RequestId == request.Id && !comment.IsInternal)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => (int?)comment.AuthorId)
            .FirstOrDefault() != request.RequesterId;
}
