using System.Globalization;
using System.Text.RegularExpressions;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IRequesterAssistantService
{
    /// <summary>
    /// One turn of the Requester's assistant. It reads only the signed-in person's own requests (and the approvals waiting for their
    /// decision), never an internal note, never changes anything, and answers from facts the code worked out. 404 when it is switched off.
    /// </summary>
    Task<AssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// The same idea as the Assignee's assistant, for the person who asks: the code builds the picture and the model only reads it. It
/// collects their open requests and ranks them by what needs them first, counts them, attaches the public messages and the requests
/// resolved lately, the approvals waiting for their decision, and what each kind of request needs. Every name, address and reference is
/// removed before a model sees it. The model may ask once for more (a whole public conversation, or older resolved requests), and its
/// answer is used only when every request it names is one it was given; otherwise the basic answer, written from the same facts, takes its
/// place. The cards under an answer come from the database.
/// </summary>
public sealed class RequesterAssistantService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, ISettingsService settings, TimeProvider clock) : IRequesterAssistantService
{
    public const string OffTopicReply = "I can help with your own requests, approvals waiting for you and how the help desk works. Ask me about those, for example whether you need to do anything.";

    private const int MostOpenRequests = 300;
    private const int MostComments = 3000;
    private const int MostToDecide = 20;
    private const int NoteLength = 300;
    private const int ReasonLength = 500;

    private sealed record Built(RequesterWorkspace Workspace, AiRedactionSession Session, Dictionary<string, AssistantService.Seen> Known, Dictionary<string, int> Ids, Dictionary<string, string> Aliases, TimeSpan Offset);

    public async Task<AssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken)
    {
        if (!features.RequesterAssistantEnabled)
        {
            throw new NotFoundException("The assistant is not available.");
        }

        var now = clock.GetUtcNow();
        var offset = TimeSpan.FromMinutes(Math.Clamp(dto.UtcOffsetMinutes, -840, 840));
        var asked = dto.Messages.Where(message => !string.IsNullOrWhiteSpace(message.Text)).TakeLast(AiService.MaxAssistantMessages).ToList();

        var built = await BuildAsync(actorId, now, offset, asked.Select(message => message.Text), cancellationToken);
        var messages = asked
            .Select(message => new AssistantMessage(message.FromUser, AssistantService.Prepare(built.Known, built.Aliases, built.Session, message.Text, message.FromUser ? AiService.MaxAssistantQuestionLength : 2500)))
            .ToList();

        var result = await ai.AssistRequesterAsync(new RequesterAssistRequest(messages, built.Workspace, [], false), cancellationToken);

        // The model may ask once for more. The code gives it only what belongs to the requests of this person that it already named.
        if (result.Value is { OnTopic: true, Answer: null } wants)
        {
            var (workspace, threads) = await MoreAsync(actorId, built, wants, now, cancellationToken);
            result = await ai.AssistRequesterAsync(new RequesterAssistRequest(messages, workspace, threads, true), cancellationToken);
        }

        var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        await log.ShownAsync(AiInteractionKind.Assistant, actorId, result.Source, isBasic, null, cancellationToken);
        var source = isBasic ? "basic" : "ai";
        var label = isBasic ? AssistantService.BasicLabel : AssistantService.AiLabel;
        var turn = result.Value;

        if (!turn.OnTopic || string.IsNullOrWhiteSpace(turn.Answer))
        {
            return new AssistantAnswerDto(OffTopicReply, [], source, label, false);
        }

        var text = AssistantService.Finish(turn.Answer, built.Known, built.Session);
        var cards = turn.References
            .Concat(AssistantChecks.HandlesIn(turn.Answer))
            .Where(built.Known.ContainsKey)
            .Distinct(StringComparer.Ordinal)
            .Take(AssistantChecks.MaxReferences)
            .Select(handle => built.Known[handle])
            .Select(known => new AssistantRequestCardDto(known.Id, known.Reference, known.Title, known.Status, known.Priority.ToString(), known.Sla.ToString(), known.DueText))
            .ToList();

        return new AssistantAnswerDto(text, cards, source, label, true, turn.SuggestNewRequest);
    }

    private async Task<Built> BuildAsync(int actorId, DateTimeOffset now, TimeSpan offset, IEnumerable<string> typed, CancellationToken cancellationToken)
    {
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);

        var open = await db.Requests.AsNoTracking()
            .Include(request => request.SubCategory)
            .Include(request => request.Assignee)
            .Where(request => request.RequesterId == actorId && request.Status != RequestStatus.Resolved)
            .OrderBy(request => request.Id)
            .Take(MostOpenRequests)
            .ToListAsync(cancellationToken);

        var openIds = open.Select(request => request.Id).ToList();
        var comments = await LoadCommentsAsync(openIds, cancellationToken);
        var approvals = await db.RequestApprovals.AsNoTracking()
            .Where(approval => openIds.Contains(approval.RequestId) && approval.Decision == ApprovalDecision.Pending)
            .Select(approval => new PendingApproval(approval.RequestId, approval.Approver!.FullName, approval.ApproverType, approval.RequestedAt))
            .ToListAsync(cancellationToken);

        var resolved = await LoadResolvedAsync(actorId, AssistantService.ResolvedDays, AssistantService.MostResolved, now, cancellationToken);

        // A reference the person typed that is not on the lists (resolved long ago, or past the cut-off) is added, if it is theirs.
        var listedReferences = open.Select(AssistantService.ReferenceOf).Concat(resolved.Select(AssistantService.ReferenceOf)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mentioned = typed
            .SelectMany(text => AssistantService.ReferencePattern().Matches(text).Select(match => match.Value.ToUpperInvariant()))
            .Distinct()
            .Where(reference => !listedReferences.Contains(reference))
            .Take(5)
            .ToList();
        var extra = mentioned.Count == 0
            ? []
            : await db.Requests.AsNoTracking()
                .Include(request => request.SubCategory)
                .Include(request => request.Assignee)
                .Where(request => request.RequesterId == actorId && mentioned.Contains(request.Reference))
                .ToListAsync(cancellationToken);
        var extraOpen = extra.Where(request => request.Status != RequestStatus.Resolved).ToList();
        var extraResolved = extra.Where(request => request.Status == RequestStatus.Resolved).ToList();
        var extraApprovals = extraOpen.Count == 0
            ? []
            : await db.RequestApprovals.AsNoTracking()
                .Where(approval => extraOpen.Select(request => request.Id).Contains(approval.RequestId) && approval.Decision == ApprovalDecision.Pending)
                .Select(approval => new PendingApproval(approval.RequestId, approval.Approver!.FullName, approval.ApproverType, approval.RequestedAt))
                .ToListAsync(cancellationToken);
        approvals = [.. approvals, .. extraApprovals];
        comments = [.. comments, .. await LoadCommentsAsync(extraOpen.Select(request => request.Id).ToList(), cancellationToken)];

        var toDecide = await db.RequestApprovals.AsNoTracking()
            .Include(approval => approval.Request).ThenInclude(request => request!.SubCategory)
            .Include(approval => approval.Request).ThenInclude(request => request!.Requester)
            .Include(approval => approval.RequestedBy)
            .Where(approval => approval.ApproverId == actorId && approval.Decision == ApprovalDecision.Pending && approval.Request!.Status != RequestStatus.Resolved)
            .OrderBy(approval => approval.RequestedAt)
            .Take(MostToDecide)
            .ToListAsync(cancellationToken);

        var people = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);
        var session = new AiRedactionSession(people);

        // Open requests: work out every fact, then rank. The model never counts, sorts or compares dates.
        var rows = open.Concat(extraOpen).Select(request =>
        {
            var thread = comments.Where(comment => comment.RequestId == request.Id).OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id).ToList();
            var lastMine = thread.LastOrDefault(comment => comment.AuthorId == actorId)?.CreatedAt;
            // What came after the person last wrote, by place in the conversation, so two messages in the same instant cannot be mixed up.
            var unread = thread.Skip(thread.FindLastIndex(comment => comment.AuthorId == actorId) + 1).Where(comment => comment.AuthorId != actorId).ToList();
            // The approver's note is worth reading, but there is nothing to answer.
            var toAnswer = unread.Where(comment => comment.Kind != CommentKind.Approval).ToList();
            var sla = SlaCalculator.Evaluate(request, now, atRiskPercent);
            var minutes = sla.State is SlaState.Paused ? (int?)null : sla.RemainingMinutes;
            // Support waits for the person only until they answer (the rule of RequesterReplies, on the messages already loaded).
            var needsMe = request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Information && thread.LastOrDefault()?.AuthorId != actorId;
            var lastSupport = thread.LastOrDefault(comment => comment.AuthorId != actorId)?.CreatedAt ?? request.UpdatedAt;
            var approval = approvals.Where(item => item.RequestId == request.Id).OrderByDescending(item => item.RequestedAt).FirstOrDefault();
            var attention = RequesterAttention.Score(new RequesterAttentionInput(
                needsMe,
                needsMe ? HoursSince(now, lastSupport) : 0,
                toAnswer.Count > 0,
                toAnswer.Count > 0 ? HoursSince(now, toAnswer[0].CreatedAt) : 0,
                sla.State,
                request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Approval,
                request.ReopenCount));

            return (Request: request, Sla: sla, Minutes: minutes, Thread: thread, LastMine: lastMine, Unread: unread, NeedsMe: needsMe, Approval: approval, Attention: attention);
        })
        .OrderByDescending(row => row.Attention.Score)
        .ThenByDescending(row => row.Request.UpdatedAt)
        .ThenBy(row => row.Request.Id)
        .ToList();

        var known = new Dictionary<string, AssistantService.Seen>(StringComparer.Ordinal);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var next = 0;

        string NewHandle(Request request, AssistantService.Seen info)
        {
            var handle = $"[REQ_{(++next).ToString(CultureInfo.InvariantCulture)}]";
            known[handle] = info;
            ids[handle] = request.Id;
            return handle;
        }

        var shownRows = rows.Select((row, index) => (Row: row, Rank: index + 1))
            .Where(item => item.Rank <= AssistantService.MostOpenShown || mentioned.Contains(AssistantService.ReferenceOf(item.Row.Request), StringComparer.OrdinalIgnoreCase))
            .ToList();

        var tickets = new List<RequesterTicket>();
        foreach (var (row, rank) in shownRows)
        {
            var request = row.Request;
            var due = AssistantService.DueText(row.Sla, row.Minutes);
            var status = StatusTransitions.Label(request.Status, request.HoldReason);
            var handle = NewHandle(request, new AssistantService.Seen(request.Id, AssistantService.ReferenceOf(request), request.Title, status, request.Priority, row.Sla.State, due));
            tickets.Add(new RequesterTicket(
                handle,
                session.Redact(request.Title, 150),
                request.SubCategory!.Name,
                request.Priority,
                status,
                row.Sla.State,
                due,
                AssistantService.Local(request.CreatedAt, offset),
                AssistantService.Local(row.Thread.LastOrDefault()?.CreatedAt is { } lastWrite && lastWrite > request.UpdatedAt ? lastWrite : request.UpdatedAt, offset),
                request.Assignee is null ? null : session.Redact(request.Assignee.FullName, 100),
                WaitingOn(request, row.NeedsMe, row.Approval is null ? null : (session.Redact(row.Approval.ApproverName, 100), row.Approval.ApproverType, row.Approval.RequestedAt), offset),
                row.NeedsMe,
                request.SubCategory.IsOutage,
                request.ReopenCount,
                rank,
                row.Attention.Reasons,
                AssistantService.Notes(row.Thread.TakeLast(AssistantService.NotesPerRequest), actorId, actorId, row.LastMine, offset, session)));
        }

        var resolvedTickets = await ResolvedTicketsAsync(resolved.Concat(extraResolved).DistinctBy(request => request.Id).ToList(), actorId, offset, session, NewHandle, cancellationToken);

        var decisionTickets = new List<RequesterTicket>();
        foreach (var approval in toDecide)
        {
            var request = approval.Request!;
            var status = StatusTransitions.Label(request.Status, request.HoldReason);
            var handle = NewHandle(request, new AssistantService.Seen(request.Id, AssistantService.ReferenceOf(request), request.Title, status, request.Priority, SlaState.Paused, "waiting for your decision"));
            decisionTickets.Add(new RequesterTicket(
                handle,
                session.Redact(request.Title, 150),
                request.SubCategory!.Name,
                request.Priority,
                status,
                SlaState.Paused,
                "waiting for your decision",
                AssistantService.Local(request.CreatedAt, offset),
                AssistantService.Local(request.UpdatedAt, offset),
                null,
                null,
                false,
                request.SubCategory.IsOutage,
                request.ReopenCount,
                0,
                [],
                [],
                AskedBy: session.Redact(request.Requester!.FullName, 100),
                Since: AssistantService.Local(approval.RequestedAt, offset),
                ToDecide: DecisionOf(approval, now, session)));
        }

        var counts = new RequesterCounts(
            rows.Count,
            rows.Count(row => row.Request.Status == RequestStatus.New),
            rows.Count(row => row.Request.Status == RequestStatus.InProgress),
            rows.Count(row => row.Request.Status == RequestStatus.BlockedWaitingForApproval && row.Request.HoldReason == HoldReason.Approval),
            rows.Count(row => row.NeedsMe),
            rows.Count(row => row.Request.Status == RequestStatus.BlockedWaitingForApproval && row.Request.HoldReason != HoldReason.Approval && !row.NeedsMe),
            rows.Count(row => row.Sla.State == SlaState.Overdue),
            rows.Count(row => row.Sla.State == SlaState.AtRisk),
            rows.Count(row => row.Unread.Count > 0),
            resolvedTickets.Count(ticket => ticket.CanRate),
            decisionTickets.Count,
            resolvedTickets.Count,
            resolvedTickets.Count(ticket => ticket.Rating is not null));

        // First names are turned into the placeholder of the person they belong to, when only one person in the picture has that first name.
        var aliases = AssistantService.AliasesFor(
            open.Concat(extra).Concat(resolved).Select(request => request.Assignee?.FullName).OfType<string>()
                .Concat(approvals.Select(approval => approval.ApproverName))
                .Concat(toDecide.Select(approval => approval.Request!.Requester!.FullName))
                .Concat(toDecide.Select(approval => approval.RequestedBy?.FullName).OfType<string>()),
            session);

        var local = now + offset;
        var catalogue = await CatalogueAsync(cancellationToken);
        var workspace = new RequesterWorkspace(
            AssistantService.Local(now, offset),
            local.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture),
            $"Times are in the person's local time (UTC{(offset < TimeSpan.Zero ? "-" : "+")}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}).",
            counts,
            tickets,
            Math.Max(0, rows.Count - shownRows.Count),
            resolvedTickets,
            AssistantService.ResolvedDays,
            decisionTickets,
            catalogue);

        return new Built(workspace, session, known, ids, aliases, offset);
    }

    /// <summary>What the approver reads on the Pending Approvals page for this request, and nothing more.</summary>
    private DecisionFacts DecisionOf(RequestApproval approval, DateTimeOffset now, AiRedactionSession session)
    {
        var request = approval.Request!;
        List<string> facts = [];

        facts.Add(approval.Kind == ApprovalKind.AssigneeHold
            ? $"support put it on hold to ask for this approval{(approval.RequestedBy is { } staff ? $" (asked by {session.Redact(staff.FullName, 100)})" : string.Empty)}"
            : "this kind of request always needs an approval before support starts");

        if (request.VpnStartDate is { } start)
        {
            facts.Add($"access from {start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                + (request.VpnDurationMonths is { } months ? $" for {months.ToString(CultureInfo.InvariantCulture)} {(months == 1 ? "month" : "months")}, to {start.AddMonths(months).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : string.Empty));
        }

        if (!string.IsNullOrWhiteSpace(request.TargetSystem))
        {
            facts.Add($"system or application: {session.Redact(request.TargetSystem, 100)}");
        }

        if (ApprovalReminderService.DueAt(approval.RequestedAt, settings) <= now)
        {
            facts.Add("has waited too long");
        }

        return new DecisionFacts(
            session.Redact(string.IsNullOrWhiteSpace(request.VpnReason) ? request.Description : request.VpnReason, ReasonLength),
            facts,
            approval.Kind == ApprovalKind.AssigneeHold && !string.IsNullOrWhiteSpace(approval.RequestNote) ? session.Redact(approval.RequestNote, NoteLength) : null);
    }

    private sealed record PendingApproval(int RequestId, string ApproverName, ApproverType ApproverType, DateTimeOffset RequestedAt);

    private async Task<List<RequesterCatalogueItem>> CatalogueAsync(CancellationToken cancellationToken)
    {
        var items = await db.SubCategories.AsNoTracking().Where(item => item.IsActive).OrderBy(item => item.SortOrder).ThenBy(item => item.Id).ToListAsync(cancellationToken);
        return items.Select(item =>
        {
            List<string> needs = [];
            if (item.RequiresApproval || item.RequiresVpnDetails)
            {
                needs.Add("an approval first (the reporting manager, or an Admin when there is none)");
            }

            if (item.AssetTagRule != FieldRule.Hidden)
            {
                needs.Add(item.AssetTagRule == FieldRule.Required ? "the asset tag of the device" : "the asset tag of the device (optional)");
            }

            if (item.DeviceTypeRule != FieldRule.Hidden)
            {
                needs.Add(item.DeviceTypeRule == FieldRule.Required ? "the type of device" : "the type of device (optional)");
            }

            if (item.RequiresTargetSystem)
            {
                needs.Add("the system or application");
            }

            if (item.RequiresVpnDetails)
            {
                needs.Add("the start date, the number of months (at most 3) and the reason");
            }

            if (item.IsOutage)
            {
                needs.Add("treated as an outage that affects many people");
            }

            return new RequesterCatalogueItem(
                item.Name,
                item.Description,
                item.DefaultPriority,
                AssistantAttention.Duration(settings.GetSlaTargetMinutes(item.DefaultPriority)),
                needs.Count == 0 ? "just a description of the problem" : string.Join("; ", needs));
        }).ToList();
    }

    /// <summary>Only what the person is allowed to read: an internal note is never loaded.</summary>
    private async Task<List<AssistantService.Comment>> LoadCommentsAsync(List<int> requestIds, CancellationToken cancellationToken)
    {
        if (requestIds.Count == 0)
        {
            return [];
        }

        return await db.RequestComments.AsNoTracking()
            .Where(comment => requestIds.Contains(comment.RequestId) && !comment.IsInternal)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new AssistantService.Comment(comment.Id, comment.RequestId, comment.AuthorId, comment.IsInternal, comment.Body, comment.CreatedAt, comment.Kind, comment.HoldReason))
            .Take(MostComments)
            .ToListAsync(cancellationToken);
    }

    private Task<List<Request>> LoadResolvedAsync(int actorId, int days, int most, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-days);
        return db.Requests.AsNoTracking()
            .Include(request => request.SubCategory)
            .Include(request => request.Assignee)
            .Where(request => request.RequesterId == actorId && request.Status == RequestStatus.Resolved && request.ResolvedAt >= since)
            .OrderByDescending(request => request.ResolvedAt)
            .Take(most)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<RequesterTicket>> ResolvedTicketsAsync(
        List<Request> resolved,
        int actorId,
        TimeSpan offset,
        AiRedactionSession session,
        Func<Request, AssistantService.Seen, string> newHandle,
        CancellationToken cancellationToken)
    {
        if (resolved.Count == 0)
        {
            return [];
        }

        var ids = resolved.Select(request => request.Id).ToList();
        var comments = await LoadCommentsAsync(ids, cancellationToken);
        var ratings = await db.RequestRatings.AsNoTracking().Where(rating => ids.Contains(rating.RequestId)).ToListAsync(cancellationToken);

        var tickets = new List<RequesterTicket>();
        foreach (var request in resolved)
        {
            var thread = comments.Where(comment => comment.RequestId == request.Id).OrderBy(comment => comment.CreatedAt).ToList();
            var rating = ratings.FirstOrDefault(item => item.RequestId == request.Id);
            var rejected = request.ResolutionType == ResolutionType.RejectedByApprover;
            var due = rejected ? "closed, approval rejected" : $"on {AssistantService.Local(request.ResolvedAt ?? request.UpdatedAt, offset)[..10]}";
            var handle = newHandle(request, new AssistantService.Seen(request.Id, AssistantService.ReferenceOf(request), request.Title, "Resolved", request.Priority, SlaState.Met, due));
            tickets.Add(new RequesterTicket(
                handle,
                session.Redact(request.Title, 150),
                request.SubCategory!.Name,
                request.Priority,
                "Resolved",
                SlaState.Met,
                due,
                AssistantService.Local(request.CreatedAt, offset),
                AssistantService.Local(request.UpdatedAt, offset),
                request.Assignee is null ? null : session.Redact(request.Assignee.FullName, 100),
                null,
                false,
                request.SubCategory.IsOutage,
                request.ReopenCount,
                0,
                [],
                AssistantService.Notes(thread.TakeLast(2), actorId, actorId, DateTimeOffset.MaxValue, offset, session),
                AssistantService.Local(request.ResolvedAt ?? request.UpdatedAt, offset),
                rejected ? "Closed because the approval was rejected; it cannot be reopened" : "Completed",
                rating?.Score,
                !rejected && rating is null));
        }

        return tickets;
    }

    /// <summary>The second round: what the model asked for, limited to the person's own requests it was already given.</summary>
    private async Task<(RequesterWorkspace Workspace, IReadOnlyList<AssistantThread> Threads)> MoreAsync(int actorId, Built built, AssistantTurn wants, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var workspace = built.Workspace;
        var threads = new List<AssistantThread>();

        foreach (var handle in wants.NeedThreads.Where(built.Ids.ContainsKey).Distinct(StringComparer.Ordinal).Take(AssistantChecks.MaxThreads))
        {
            var id = built.Ids[handle];
            var own = await db.Requests.AsNoTracking().AnyAsync(item => item.Id == id && item.RequesterId == actorId, cancellationToken);
            if (!own)
            {
                continue;
            }

            var comments = (await db.RequestComments.AsNoTracking()
                    .Where(comment => comment.RequestId == id && !comment.IsInternal)
                    .OrderByDescending(comment => comment.CreatedAt).ThenByDescending(comment => comment.Id)
                    .Select(comment => new AssistantService.Comment(comment.Id, comment.RequestId, comment.AuthorId, comment.IsInternal, comment.Body, comment.CreatedAt, comment.Kind, comment.HoldReason))
                    .Take(AssistantService.NotesPerThread)
                    .ToListAsync(cancellationToken))
                .OrderBy(comment => comment.CreatedAt).ToList();
            var lastMine = comments.LastOrDefault(comment => comment.AuthorId == actorId)?.CreatedAt;

            var history = (await db.RequestHistories.AsNoTracking()
                    .Where(item => item.RequestId == id)
                    .VisibleTo(Roles.Requester)
                    .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
                    .Take(AssistantService.EventsPerThread)
                    .ToListAsync(cancellationToken))
                .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id)
                .Select(item => $"{AssistantService.Local(item.CreatedAt, built.Offset)} {AiWords.Event(item, built.Session.Redact)}")
                .ToList();

            threads.Add(new AssistantThread(handle, AssistantService.Notes(comments, actorId, actorId, lastMine, built.Offset, built.Session, NoteLength), history));
        }

        if (wants.NeedResolvedDays is { } days and > 0 and <= AssistantChecks.MaxResolvedDays)
        {
            var older = await LoadResolvedAsync(actorId, days, AssistantService.MostResolvedWhenAsked, now, cancellationToken);
            var kept = workspace.Resolved.Select(ticket => ticket.Handle).ToHashSet(StringComparer.Ordinal);
            var already = built.Known.Where(pair => kept.Contains(pair.Key)).Select(pair => pair.Value.Id).ToHashSet();
            var fresh = older.Where(request => !already.Contains(request.Id)).ToList();

            var next = built.Known.Count;
            string NewHandle(Request request, AssistantService.Seen info)
            {
                var handle = $"[REQ_{(++next).ToString(CultureInfo.InvariantCulture)}]";
                built.Known[handle] = info;
                built.Ids[handle] = request.Id;
                return handle;
            }

            var more = await ResolvedTicketsAsync(fresh, actorId, built.Offset, built.Session, NewHandle, cancellationToken);
            workspace = workspace with { Resolved = [.. workspace.Resolved, .. more], ResolvedDays = days };
        }

        return (workspace, threads);
    }

    private static string? WaitingOn(Request request, bool needsMe, (string Name, ApproverType Type, DateTimeOffset Since)? approval, TimeSpan offset) => request.Status switch
    {
        RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.Approval => approval is { } pending
            ? $"an approval from {pending.Name} ({(pending.Type == ApproverType.ReportingManager ? "your reporting manager" : "an Admin")}) since {AssistantService.Local(pending.Since, offset)}"
            : "an approval",
        RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.Information => needsMe ? "your information" : "support to read your answer",
        RequestStatus.BlockedWaitingForApproval => "a third party",
        _ => null,
    };

    private static int HoursSince(DateTimeOffset now, DateTimeOffset then) => (int)Math.Max(0, (now - then).TotalHours);
}
