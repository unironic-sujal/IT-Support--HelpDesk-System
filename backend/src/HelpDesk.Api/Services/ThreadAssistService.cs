using System.Globalization;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IThreadAssistService
{
    /// <summary>
    /// A short summary of the conversation on a request, for an Assignee or an Admin. Internal notes are included: the reader is
    /// staff. Order of refusal: 404 outside the person's view, 403 for a Requester, 409 when nobody has written anything yet.
    /// </summary>
    Task<CatchUpDto> CatchUpAsync(int actorId, string role, int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// A draft of a public reply, for an Assignee or an Admin. It is written from the public conversation only, so nothing from an
    /// internal note can reach a draft the Requester will read. Nothing is posted: the person reads it, changes it and posts it.
    /// </summary>
    Task<ReplyDraftAnswerDto> DraftReplyAsync(int actorId, string role, int requestId, string? hint, CancellationToken cancellationToken);
}

/// <summary>
/// The model sees redacted text only. For the catch-up it reads the last 30 messages with who wrote them. For the draft it writes
/// the body of the reply and the code adds the greeting and the sign-off, so no name is ever sent to the model to be used. Whose turn it
/// is, is worked out here and given as a fact (see <see cref="ThreadFacts"/>), so neither help has to guess it from the messages.
/// </summary>
public sealed class ThreadAssistService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log) : IThreadAssistService
{
    public const int MostMessages = 30;

    private sealed record PublicMessage(int AuthorId, CommentKind Kind, DateTimeOffset CreatedAt);

    private sealed record Loaded(string RequesterName, ThreadRequest Thread, int Count, AiRedactionSession Session);

    public async Task<CatchUpDto> CatchUpAsync(int actorId, string role, int requestId, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(actorId, role, requestId, includeInternal: true, cancellationToken);
        if (loaded.Count == 0)
        {
            throw new ConflictException("Nobody has written on this request yet, so there is nothing to catch up on.");
        }

        var result = await ai.CatchUpAsync(loaded.Thread, cancellationToken);
        var isBasic = IsBasic(result);
        var interactionId = await log.ShownAsync(AiInteractionKind.CatchUp, actorId, result.Source, isBasic, requestId, cancellationToken);

        return new CatchUpDto(
            result.Value.Select(line => loaded.Session.Restore(line).Trim()).ToList(),
            loaded.Count,
            isBasic ? "basic" : "ai",
            isBasic ? "Basic summary" : "AI summary",
            interactionId);
    }

    public async Task<ReplyDraftAnswerDto> DraftReplyAsync(int actorId, string role, int requestId, string? hint, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(actorId, role, requestId, includeInternal: false, cancellationToken);
        var result = await ai.DraftReplyAsync(new ReplyDraftRequest(loaded.Thread, loaded.Session.Redact(hint, 300)), cancellationToken);
        var isBasic = IsBasic(result);

        var staffName = await db.Users.AsNoTracking().Where(user => user.Id == actorId).Select(user => user.FullName).FirstAsync(cancellationToken);
        var body = loaded.Session.Restore(result.Value).Trim();
        var text = $"Hi {FirstName(loaded.RequesterName)},\n\n{body}\n\nThanks,\n{FirstName(staffName)}";

        var interactionId = await log.ShownAsync(AiInteractionKind.ReplyDraft, actorId, result.Source, isBasic, requestId, cancellationToken);
        return new ReplyDraftAnswerDto(text, isBasic ? "basic" : "ai", isBasic ? "Basic draft" : "AI draft", interactionId);
    }

    private static bool IsBasic<T>(AiResult<T> result) => result.IsFallback || result.Source == RuleBasedAiProvider.Name;

    private static string FirstName(string fullName) =>
        fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? fullName;

    private async Task<Loaded> LoadAsync(int actorId, string role, int requestId, bool includeInternal, CancellationToken cancellationToken)
    {
        if (!features.WorkbenchEnabled)
        {
            throw new NotFoundException("This help is not available.");
        }

        var request = await db.Requests
            .AsNoTracking()
            .Where(item => item.Id == requestId)
            .Select(item => new
            {
                item.RequesterId,
                item.AssigneeId,
                item.Status,
                item.HoldReason,
                item.ResolvedAt,
                item.ResolutionType,
                item.ReopenCount,
                item.Title,
                item.Description,
                SubCategory = item.SubCategory!.Name,
                RequesterName = item.Requester!.FullName,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, actorId, role, await db.IsApproverAsync(requestId, actorId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (!RequestPermissions.IsStaff(role))
        {
            throw new ForbiddenException("Only an Assignee or an Admin can use this help.");
        }

        // The last messages, oldest first. Without internal notes when the result is something the Requester will read.
        var rows = await db.RequestComments
            .AsNoTracking()
            .Where(comment => comment.RequestId == requestId && (includeInternal || !comment.IsInternal))
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new { comment.AuthorId, comment.IsInternal, comment.Body, comment.CreatedAt, comment.Kind, comment.HoldReason })
            .Take(MostMessages)
            .ToListAsync(cancellationToken);
        rows.Reverse();

        var names = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);
        var session = new AiRedactionSession(names);

        var messages = rows
            .Select(row => new ThreadMessage(
                row.IsInternal ? ThreadVoice.InternalNote : row.AuthorId == request.RequesterId ? ThreadVoice.Requester : ThreadVoice.Support,
                row.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                session.Redact(row.Body, 500),
                AiWords.About(row.Kind, row.HoldReason)))
            .ToList();

        // Whoever wrote the last public message decides whose turn it is, the same way as RequesterReplies does for the queue.
        var last = await db.RequestComments
            .AsNoTracking()
            .Where(comment => comment.RequestId == requestId && !comment.IsInternal)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new PublicMessage(comment.AuthorId, comment.Kind, comment.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
        var requesterWroteLast = last is not null && last.AuthorId == request.RequesterId;
        var wroteAfterClosing = requesterWroteLast && request.ResolvedAt is { } resolvedAt && last!.CreatedAt > resolvedAt;

        ThreadMoment moment;
        string waitingOn;
        switch (request.Status)
        {
            case RequestStatus.Resolved when request.ResolutionType == ResolutionType.RejectedByApprover:
                moment = ThreadMoment.ClosedByRejection;
                waitingOn = wroteAfterClosing ? "support (the requester wrote after the approval was rejected)" : "nobody (it was closed because the approval was rejected, and it cannot be reopened)";
                break;
            case RequestStatus.Resolved:
                moment = wroteAfterClosing ? ThreadMoment.WroteAfterResolved : ThreadMoment.Resolved;
                waitingOn = wroteAfterClosing ? "support (the requester wrote after it was resolved)" : "nobody (it is resolved)";
                break;
            case RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.Information:
                moment = requesterWroteLast ? ThreadMoment.Answered : ThreadMoment.AskedForInformation;
                waitingOn = requesterWroteLast ? "support (the requester has answered)" : "the requester (support asked for information and has no answer yet)";
                break;
            case RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.ThirdParty:
                moment = ThreadMoment.WaitingForThirdParty;
                waitingOn = "a third party";
                break;
            case RequestStatus.BlockedWaitingForApproval:
                moment = ThreadMoment.WaitingForApproval;
                waitingOn = await ApprovalWaitAsync(requestId, includeInternal, session, cancellationToken);
                break;
            default:
                var reopened = last?.Kind == CommentKind.Reopening;
                moment = reopened && requesterWroteLast ? ThreadMoment.Reopened
                    : requesterWroteLast ? ThreadMoment.RequesterWrote
                    : request.Status == RequestStatus.New ? ThreadMoment.NotStarted
                    : ThreadMoment.InProgress;
                waitingOn = request.AssigneeId is null ? "an Admin (nobody is assigned yet)"
                    : reopened ? "support (it was reopened and nobody has replied yet)"
                    : requesterWroteLast ? "support (the requester's last message has no reply yet)"
                    : request.Status == RequestStatus.New ? "support (work has not started)"
                    : "support (it is in progress)";
                break;
        }

        // Between staff, so it never goes with something the Requester will read.
        var ask = includeInternal
            ? await db.ReassignAsks.AsNoTracking()
                .Where(item => item.RequestId == requestId && item.Outcome == ReassignAskOutcome.Pending)
                .Select(item => item.Reason)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        var thread = new ThreadRequest(
            session.Redact(request.Title, 150),
            session.Redact(request.Description, 2000),
            StatusText(request.Status, request.HoldReason, request.ResolutionType),
            request.SubCategory,
            messages,
            new ThreadFacts(moment, waitingOn, request.ReopenCount, ask is null ? null : session.Redact(ask, 250)));

        return new Loaded(request.RequesterName, thread, messages.Count, session);
    }

    /// <summary>Who must approve. Staff read who it is and since when; a draft for the Requester only needs the kind of approver.</summary>
    private async Task<string> ApprovalWaitAsync(int requestId, bool forStaff, AiRedactionSession session, CancellationToken cancellationToken)
    {
        var approval = await db.RequestApprovals
            .AsNoTracking()
            .Where(item => item.RequestId == requestId && item.Decision == ApprovalDecision.Pending)
            .OrderByDescending(item => item.RequestedAt)
            .Select(item => new { item.ApproverType, item.RequestedAt, Approver = item.Approver!.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        if (approval is null)
        {
            return "an approval";
        }

        var kind = approval.ApproverType == ApproverType.ReportingManager ? "the requester's reporting manager" : "an Admin";
        return forStaff
            ? $"an approval from {session.Redact(approval.Approver, 100)} ({kind}) since {approval.RequestedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}"
            : $"an approval by {kind}";
    }

    /// <summary>The status as it is on screen, with what a hold waits for.</summary>
    private static string StatusText(RequestStatus status, HoldReason? holdReason, ResolutionType? resolution)
    {
        var label = StatusTransitions.Label(status, holdReason);
        return (status, holdReason) switch
        {
            (RequestStatus.BlockedWaitingForApproval, HoldReason.Information) => $"{label} (for information from the requester)",
            (RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty) => $"{label} (for a third party)",
            (RequestStatus.Resolved, _) when resolution == ResolutionType.RejectedByApprover => $"{label} (closed by a rejected approval)",
            _ => label,
        };
    }
}
