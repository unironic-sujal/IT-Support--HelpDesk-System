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

public interface IAssistantService
{
    /// <summary>
    /// One turn of the Assignee's assistant. It reads only the signed-in Assignee's own requests, never changes anything, and answers
    /// from facts the code worked out. 404 when the assistant is switched off.
    /// </summary>
    Task<AssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// The code builds the picture and the model only reads it. For one Assignee it collects their open requests, ranks them by fixed rules,
/// counts them, attaches the latest messages and the requests they resolved lately, and removes every name, address and reference before a
/// model sees it: requests are tokens such as [REQ_3]. The model may ask once for more (a whole conversation, or older resolved
/// requests). Its answer is used only when every request it names is one it was given; otherwise the basic answer, written from the same
/// facts, takes its place. The real references and names are put back afterwards, and the cards under an answer come from the database.
/// </summary>
public sealed partial class AssistantService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, ISettingsService settings, TimeProvider clock) : IAssistantService
{
    public const string OffTopicReply = "I can help with your own requests and with how the help desk works. Ask me about those, for example what needs your attention first.";
    public const string BasicLabel = "Basic answer";
    public const string AiLabel = "AI answer";
    public const int MostOpenShown = 60;
    public const int MostExtraShown = 8;
    public const int ResolvedDays = 14;
    public const int MostResolved = 20;
    public const int MostResolvedWhenAsked = 40;
    public const int NotesPerRequest = 3;
    public const int NotesPerThread = 30;
    public const int EventsPerThread = 15;

    private const int MostOpenRequests = 1000;
    private const int MostComments = 3000;
    private const int NoteLength = 300;
    private const int MinimumAliasLength = 3;

    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase) { "will", "mark", "grace", "hope", "may", "bill", "dawn", "rich", "art", "pat", "sue", "gift", "joy", "faith" };

    /// <summary>What a card and a reference need to know about a request the model was given.</summary>
    internal sealed record Seen(int Id, string Reference, string Title, string Status, Priority Priority, SlaState Sla, string DueText);

    internal sealed record Comment(int Id, int RequestId, int AuthorId, bool IsInternal, string Body, DateTimeOffset CreatedAt, CommentKind Kind = CommentKind.Reply, HoldReason? HoldReason = null);

    private sealed record Built(AssistantWorkspace Workspace, AiRedactionSession Session, Dictionary<string, Seen> Known, Dictionary<string, int> Ids, Dictionary<string, string> Aliases, TimeSpan Offset);

    public async Task<AssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken)
    {
        if (!features.AssistantEnabled)
        {
            throw new NotFoundException("The assistant is not available.");
        }

        var now = clock.GetUtcNow();
        var offset = TimeSpan.FromMinutes(Math.Clamp(dto.UtcOffsetMinutes, -840, 840));
        var asked = dto.Messages.Where(message => !string.IsNullOrWhiteSpace(message.Text)).TakeLast(AiService.MaxAssistantMessages).ToList();

        var built = await BuildAsync(actorId, now, offset, asked.Select(message => message.Text), cancellationToken);
        var messages = asked.Select(message => new AssistantMessage(message.FromUser, Prepare(built, message.Text, message.FromUser ? AiService.MaxAssistantQuestionLength : 2500))).ToList();

        var result = await ai.AssistAsync(new AssistantRequest(messages, built.Workspace, [], false), cancellationToken);

        // The model may ask once for more. The code gives it only what belongs to this Assignee's requests it already named.
        if (result.Value is { OnTopic: true, Answer: null } wants)
        {
            var (workspace, threads) = await MoreAsync(actorId, built, wants, now, cancellationToken);
            result = await ai.AssistAsync(new AssistantRequest(messages, workspace, threads, true), cancellationToken);
        }

        var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        await log.ShownAsync(AiInteractionKind.Assistant, actorId, result.Source, isBasic, null, cancellationToken);
        var source = isBasic ? "basic" : "ai";
        var label = isBasic ? BasicLabel : AiLabel;
        var turn = result.Value;

        if (!turn.OnTopic || string.IsNullOrWhiteSpace(turn.Answer))
        {
            return new AssistantAnswerDto(OffTopicReply, [], source, label, false);
        }

        var text = Finish(turn.Answer, built);
        var cards = turn.References
            .Concat(AssistantChecks.HandlesIn(turn.Answer))
            .Where(built.Known.ContainsKey)
            .Distinct(StringComparer.Ordinal)
            .Take(AssistantChecks.MaxReferences)
            .Select(handle => built.Known[handle])
            .Select(known => new AssistantRequestCardDto(known.Id, known.Reference, known.Title, known.Status, known.Priority.ToString(), known.Sla.ToString(), known.DueText))
            .ToList();

        return new AssistantAnswerDto(text, cards, source, label, true);
    }

    private async Task<Built> BuildAsync(int actorId, DateTimeOffset now, TimeSpan offset, IEnumerable<string> typed, CancellationToken cancellationToken)
    {
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var todayStart = new DateTimeOffset(((now + offset).Date), offset).ToUniversalTime();

        var open = await db.Requests.AsNoTracking()
            .Include(request => request.SubCategory)
            .Include(request => request.Requester)
            .Where(request => request.AssigneeId == actorId && request.Status != RequestStatus.Resolved)
            .OrderBy(request => request.Id)
            .Take(MostOpenRequests)
            .ToListAsync(cancellationToken);

        var openIds = open.Select(request => request.Id).ToList();
        var comments = await LoadCommentsAsync(openIds, cancellationToken);
        var approvals = await db.RequestApprovals.AsNoTracking()
            .Where(approval => openIds.Contains(approval.RequestId) && approval.Decision == ApprovalDecision.Pending)
            .Select(approval => new { approval.RequestId, ApproverName = approval.Approver!.FullName, approval.ApproverType, approval.RequestedAt })
            .ToListAsync(cancellationToken);

        var resolved = await LoadResolvedAsync(actorId, ResolvedDays, MostResolved, now, cancellationToken);

        // A reference the Assignee typed that is not on the lists (a request resolved long ago, or one past the cut-off) is added, if it is theirs.
        var listedReferences = open.Select(request => ReferenceOf(request)).Concat(resolved.Select(request => ReferenceOf(request))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mentioned = typed.SelectMany(text => ReferencePattern().Matches(text).Select(match => match.Value.ToUpperInvariant())).Distinct().Where(reference => !listedReferences.Contains(reference)).Take(5).ToList();
        var extra = mentioned.Count == 0
            ? []
            : await db.Requests.AsNoTracking()
                .Include(request => request.SubCategory)
                .Include(request => request.Requester)
                .Where(request => request.AssigneeId == actorId && mentioned.Contains(request.Reference))
                .ToListAsync(cancellationToken);
        var extraOpen = extra.Where(request => request.Status != RequestStatus.Resolved).ToList();
        var extraResolved = extra.Where(request => request.Status == RequestStatus.Resolved).ToList();
        comments = comments.Concat(await LoadCommentsAsync(extraOpen.Select(request => request.Id).ToList(), cancellationToken)).ToList();

        var openNow = openIds.Concat(extraOpen.Select(request => request.Id)).ToList();
        var asks = await db.ReassignAsks.AsNoTracking()
            .Where(ask => openNow.Contains(ask.RequestId) && ask.Outcome == ReassignAskOutcome.Pending)
            .ToDictionaryAsync(ask => ask.RequestId, cancellationToken);
        var self = await LoadSelfAsync(actorId, cancellationToken);

        var people = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);
        var session = new AiRedactionSession(people);

        // Open requests: work out every fact, then rank. The model never counts, sorts or compares dates.
        var rows = open.Concat(extraOpen).Select(request =>
        {
            var mine = comments.Where(comment => comment.RequestId == request.Id).OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id).ToList();
            var lastMine = mine.LastOrDefault(comment => comment.AuthorId == actorId)?.CreatedAt;

            // Whose turn it is follows the same rule as the queue (see RequesterReplies): the last public message decides, and an internal
            // note changes nothing, because the requester never saw it.
            var last = mine.LastOrDefault(comment => !comment.IsInternal);
            var waiting = last is not null && last.AuthorId == request.RequesterId;
            var answered = waiting && request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Information;
            var sla = SlaCalculator.Evaluate(request, now, atRiskPercent);
            var minutes = sla.State is SlaState.Paused ? (int?)null : sla.RemainingMinutes;
            var approval = approvals.Where(item => item.RequestId == request.Id).OrderByDescending(item => item.RequestedAt).FirstOrDefault();
            var attention = AssistantAttention.Score(new AttentionInput(
                request.Status,
                request.HoldReason,
                sla.State,
                minutes,
                request.Priority,
                request.SubCategory!.IsOutage,
                waiting,
                waiting ? (int)(now - last!.CreatedAt).TotalHours : 0,
                request.ReopenCount,
                request.AssignedAt is { } assigned ? (int)Math.Max(0, (now - assigned).TotalHours) : 0,
                asks.ContainsKey(request.Id)));

            return (Request: request, Sla: sla, Minutes: minutes, Mine: mine, LastMine: lastMine, Waiting: waiting, Answered: answered, Approval: approval, Attention: attention);
        })
        .OrderByDescending(row => row.Attention.Score)
        .ThenBy(row => row.Request.CreatedAt)
        .ThenBy(row => row.Request.Id)
        .ToList();

        var counts = new AssistantCounts(
            rows.Count,
            rows.Count(row => row.Request.Status == RequestStatus.New),
            rows.Count(row => row.Request.Status == RequestStatus.InProgress),
            rows.Count(row => row.Request.Status == RequestStatus.BlockedWaitingForApproval && row.Request.HoldReason == HoldReason.Approval),
            rows.Count(row => row.Request.Status == RequestStatus.BlockedWaitingForApproval && row.Request.HoldReason != HoldReason.Approval),
            rows.Count(row => row.Sla.State == SlaState.Overdue),
            rows.Count(row => row.Sla.State == SlaState.AtRisk),
            rows.Count(row => row.Waiting),
            rows.Count(row => row.Request.AssignedAt >= todayStart),
            rows.Sum(row => row.Mine.Count(comment => comment.AuthorId != actorId && comment.CreatedAt >= todayStart)),
            rows.Count(row => row.Answered),
            rows.Count(row => IsHeldFor(row.Request, HoldReason.Information) && !row.Answered),
            rows.Count(row => IsHeldFor(row.Request, HoldReason.ThirdParty)),
            rows.Count(row => asks.ContainsKey(row.Request.Id)));

        // In a long queue, answered holds and asks to reassign are given even when they rank past the cut-off, because they are asked about as a group.
        var worthShowing = rows.Where(row => row.Answered).Take(MostExtraShown)
            .Concat(rows.Where(row => asks.ContainsKey(row.Request.Id)).Take(MostExtraShown))
            .Select(row => row.Request.Id)
            .ToHashSet();
        var shownRows = rows.Select((row, index) => (Row: row, Rank: index + 1))
            .Where(item => item.Rank <= MostOpenShown || worthShowing.Contains(item.Row.Request.Id) || mentioned.Contains(ReferenceOf(item.Row.Request), StringComparer.OrdinalIgnoreCase))
            .ToList();

        var known = new Dictionary<string, Seen>(StringComparer.Ordinal);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var next = 0;

        string NewHandle(Request request, Seen info)
        {
            var handle = $"[REQ_{(++next).ToString(CultureInfo.InvariantCulture)}]";
            known[handle] = info;
            ids[handle] = request.Id;
            return handle;
        }

        var tickets = new List<AssistantTicket>();
        foreach (var (row, rank) in shownRows)
        {
            var request = row.Request;
            var due = DueText(row.Sla, row.Minutes);
            var status = StatusTransitions.Label(request.Status, request.HoldReason);
            var handle = NewHandle(request, new Seen(request.Id, ReferenceOf(request), request.Title, status, request.Priority, row.Sla.State, due));
            tickets.Add(new AssistantTicket(
                handle,
                session.Redact(request.Title, 150),
                session.Redact(request.Requester!.FullName, 100),
                request.SubCategory!.Name,
                request.Priority,
                status,
                row.Sla.State,
                due,
                row.Minutes,
                Local(request.CreatedAt, offset),
                request.AssignedAt is { } assignedAt ? Local(assignedAt, offset) : null,
                Local(row.Mine.LastOrDefault()?.CreatedAt is { } lastWrite && lastWrite > request.UpdatedAt ? lastWrite : request.UpdatedAt, offset),
                request.AssignedAt >= todayStart,
                row.Waiting,
                request.SubCategory.IsOutage,
                request.ReopenCount,
                WaitingOn(request, row.Answered, row.Approval is null ? null : (session.Redact(row.Approval.ApproverName, 100), row.Approval.ApproverType, row.Approval.RequestedAt), offset),
                rank,
                row.Attention.Reasons,
                Notes(row.Mine.TakeLast(NotesPerRequest), request.RequesterId, actorId, row.LastMine, offset, session),
                HoldAnswered: row.Answered,
                Reassign: asks.TryGetValue(request.Id, out var ask) ? new AssistantReassignAsk(Local(ask.AskedAt, offset), session.Redact(ask.Reason, 200)) : null));
        }

        var resolvedTickets = await ResolvedTicketsAsync(resolved.Concat(extraResolved).DistinctBy(request => request.Id).ToList(), actorId, offset, session, NewHandle, cancellationToken);

        // First names are turned into the placeholder of the person they belong to, when only one person in the picture has that first name.
        var aliases = AliasesFor(open.Concat(extra).Select(request => request.Requester!.FullName).Concat(approvals.Select(approval => approval.ApproverName)), session);

        var local = now + offset;
        var workspace = new AssistantWorkspace(
            Local(now, offset),
            local.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture),
            $"Times are in the Assignee's local time (UTC{(offset < TimeSpan.Zero ? "-" : "+")}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}).",
            counts,
            tickets,
            Math.Max(0, rows.Count - shownRows.Count),
            resolvedTickets,
            ResolvedDays,
            Enum.GetValues<Priority>().Select(priority => $"{priority} {AssistantAttention.Duration(settings.GetSlaTargetMinutes(priority))}").ToList(),
            self);

        return new Built(workspace, session, known, ids, aliases, offset);
    }

    private static bool IsHeldFor(Request request, HoldReason reason) => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == reason;

    /// <summary>The same facts as the availability line above the queue: whether new requests come to this Assignee, and for what.</summary>
    private async Task<AssistantSelf> LoadSelfAsync(int actorId, CancellationToken cancellationToken)
    {
        var isAvailable = await db.Users.AsNoTracking().Where(user => user.Id == actorId).Select(user => user.IsAvailable).FirstOrDefaultAsync(cancellationToken);
        var subCategories = await db.SubCategories.AsNoTracking()
            .Where(item => item.IsActive && db.AssigneeSubCategories.Any(link => link.AssigneeId == actorId && link.SubCategoryId == item.Id))
            .OrderBy(item => item.SortOrder).ThenBy(item => item.Id)
            .Select(item => item.Name)
            .ToListAsync(cancellationToken);
        return new AssistantSelf(isAvailable, subCategories);
    }

    private async Task<List<Comment>> LoadCommentsAsync(List<int> requestIds, CancellationToken cancellationToken)
    {
        if (requestIds.Count == 0)
        {
            return [];
        }

        return await db.RequestComments.AsNoTracking()
            .Where(comment => requestIds.Contains(comment.RequestId))
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new Comment(comment.Id, comment.RequestId, comment.AuthorId, comment.IsInternal, comment.Body, comment.CreatedAt, comment.Kind, comment.HoldReason))
            .Take(MostComments)
            .ToListAsync(cancellationToken);
    }

    private Task<List<Request>> LoadResolvedAsync(int actorId, int days, int most, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-days);
        return db.Requests.AsNoTracking()
            .Include(request => request.SubCategory)
            .Include(request => request.Requester)
            .Where(request => request.AssigneeId == actorId && request.Status == RequestStatus.Resolved && request.ResolvedAt >= since)
            .OrderByDescending(request => request.ResolvedAt)
            .Take(most)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<AssistantTicket>> ResolvedTicketsAsync(
        List<Request> resolved,
        int actorId,
        TimeSpan offset,
        AiRedactionSession session,
        Func<Request, Seen, string> newHandle,
        CancellationToken cancellationToken)
    {
        if (resolved.Count == 0)
        {
            return [];
        }

        var ids = resolved.Select(request => request.Id).ToList();
        var comments = await LoadCommentsAsync(ids, cancellationToken);
        var ratings = await db.RequestRatings.AsNoTracking().Where(rating => ids.Contains(rating.RequestId)).ToListAsync(cancellationToken);

        var tickets = new List<AssistantTicket>();
        foreach (var request in resolved)
        {
            var mine = comments.Where(comment => comment.RequestId == request.Id).OrderBy(comment => comment.CreatedAt).ToList();
            var rating = ratings.FirstOrDefault(item => item.RequestId == request.Id);
            var due = request.ResolutionType == ResolutionType.RejectedByApprover ? "closed by a rejected approval" : "resolved";
            var handle = newHandle(request, new Seen(request.Id, ReferenceOf(request), request.Title, "Resolved", request.Priority, SlaState.Met, due));
            tickets.Add(new AssistantTicket(
                handle,
                session.Redact(request.Title, 150),
                session.Redact(request.Requester!.FullName, 100),
                request.SubCategory!.Name,
                request.Priority,
                "Resolved",
                SlaState.Met,
                due,
                null,
                Local(request.CreatedAt, offset),
                request.AssignedAt is { } assigned ? Local(assigned, offset) : null,
                Local(request.UpdatedAt, offset),
                false,
                false,
                request.SubCategory.IsOutage,
                request.ReopenCount,
                null,
                0,
                [],
                Notes(mine.TakeLast(2), request.RequesterId, actorId, DateTimeOffset.MaxValue, offset, session),
                Local(request.ResolvedAt ?? request.UpdatedAt, offset),
                request.ResolutionType == ResolutionType.RejectedByApprover ? "Rejected by the approver" : "Completed",
                rating?.Score,
                rating?.Comment is { } feedback ? session.Redact(feedback, 300) : null));
        }

        return tickets;
    }

    /// <summary>The second round: what the model asked for, limited to requests it was already given.</summary>
    private async Task<(AssistantWorkspace Workspace, IReadOnlyList<AssistantThread> Threads)> MoreAsync(int actorId, Built built, AssistantTurn wants, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var workspace = built.Workspace;
        var threads = new List<AssistantThread>();

        foreach (var handle in wants.NeedThreads.Where(built.Ids.ContainsKey).Distinct(StringComparer.Ordinal).Take(AssistantChecks.MaxThreads))
        {
            var id = built.Ids[handle];
            var request = await db.Requests.AsNoTracking().Where(item => item.Id == id && item.AssigneeId == actorId).Select(item => new { item.RequesterId }).FirstOrDefaultAsync(cancellationToken);
            if (request is null)
            {
                continue;
            }

            var comments = (await db.RequestComments.AsNoTracking()
                    .Where(comment => comment.RequestId == id)
                    .OrderByDescending(comment => comment.CreatedAt).ThenByDescending(comment => comment.Id)
                    .Select(comment => new Comment(comment.Id, comment.RequestId, comment.AuthorId, comment.IsInternal, comment.Body, comment.CreatedAt, comment.Kind, comment.HoldReason))
                    .Take(NotesPerThread)
                    .ToListAsync(cancellationToken))
                .OrderBy(comment => comment.CreatedAt).ToList();
            var lastMine = comments.LastOrDefault(comment => comment.AuthorId == actorId)?.CreatedAt;

            var history = (await db.RequestHistories.AsNoTracking()
                    .Where(item => item.RequestId == id)
                    .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
                    .Take(EventsPerThread)
                    .ToListAsync(cancellationToken))
                .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id)
                .Select(item => $"{Local(item.CreatedAt, built.Offset)} {AiWords.Event(item, built.Session.Redact)}")
                .ToList();

            threads.Add(new AssistantThread(handle, Notes(comments, request.RequesterId, actorId, lastMine, built.Offset, built.Session, NoteLength), history));
        }

        if (wants.NeedResolvedDays is { } days and > 0 and <= AssistantChecks.MaxResolvedDays)
        {
            var older = await LoadResolvedAsync(actorId, days, MostResolvedWhenAsked, now, cancellationToken);
            var kept = workspace.Resolved.Select(ticket => ticket.Handle).ToHashSet(StringComparer.Ordinal);
            var already = built.Known.Where(pair => kept.Contains(pair.Key)).Select(pair => pair.Value.Id).ToHashSet();
            var fresh = older.Where(request => !already.Contains(request.Id)).ToList();

            var next = built.Known.Count;
            string NewHandle(Request request, Seen info)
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

    internal static IReadOnlyList<AssistantNote> Notes(IEnumerable<Comment> comments, int requesterId, int actorId, DateTimeOffset? lastMine, TimeSpan offset, AiRedactionSession session, int length = NoteLength) =>
        comments
            .Select(comment => new AssistantNote(
                comment.IsInternal ? ThreadVoice.InternalNote : comment.AuthorId == requesterId ? ThreadVoice.Requester : ThreadVoice.Support,
                Local(comment.CreatedAt, offset),
                session.Redact(comment.Body, length),
                comment.AuthorId != actorId && (lastMine is null || comment.CreatedAt > lastMine),
                AiWords.About(comment.Kind, comment.HoldReason)))
            .Where(note => note.Text.Length > 0)
            .ToList();

    private static string? WaitingOn(Request request, bool answered, (string Name, ApproverType Type, DateTimeOffset Since)? approval, TimeSpan offset) => request.Status switch
    {
        RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.Approval => approval is { } pending
            ? $"an approval from {pending.Name} ({(pending.Type == ApproverType.ReportingManager ? "the requester's reporting manager" : "an Admin")}) since {Local(pending.Since, offset)}"
            : "an approval",
        RequestStatus.BlockedWaitingForApproval when request.HoldReason == HoldReason.Information => answered ? "the Assignee, to read the requester's answer and resume work" : "information from the requester",
        RequestStatus.BlockedWaitingForApproval => "a third party",
        _ => null,
    };

    internal static string DueText(SlaSnapshot sla, int? minutes) => sla.State switch
    {
        SlaState.Overdue => minutes is < 0 ? $"overdue by {AssistantAttention.Duration(-minutes.Value)}" : "overdue",
        SlaState.AtRisk => minutes is > 0 ? $"at risk, {AssistantAttention.Duration(minutes.Value)} left" : "at risk",
        SlaState.OnTrack => minutes is > 0 ? $"on track, {AssistantAttention.Duration(minutes.Value)} left" : "on track",
        SlaState.Paused => "clock paused while on hold",
        SlaState.Met => "met its target",
        _ => "missed its target",
    };

    internal static string Local(DateTimeOffset value, TimeSpan offset) => (value.ToUniversalTime() + offset).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    internal static string ReferenceOf(Request request) =>
        string.IsNullOrEmpty(request.Reference) ? $"IT-{request.RequestNumber.ToString("D6", CultureInfo.InvariantCulture)}" : request.Reference;

    /// <summary>Gets a message ready for a model: known references become tokens, first names become placeholders, then private details are removed.</summary>
    private static string Prepare(Built built, string text, int length) => Prepare(built.Known, built.Aliases, built.Session, text, length);

    internal static string Prepare(IReadOnlyDictionary<string, Seen> known, IReadOnlyDictionary<string, string> aliases, AiRedactionSession session, string text, int length)
    {
        var withReferences = ReferencePattern().Replace(text, match =>
            known.FirstOrDefault(pair => string.Equals(pair.Value.Reference, match.Value, StringComparison.OrdinalIgnoreCase)) is { Key: not null } found ? found.Key : match.Value);

        // Private details are removed first, so a first name inside an address (ravi@example.com) is gone before the names are looked at.
        var redacted = session.Redact(withReferences, length);
        foreach (var (firstName, placeholder) in aliases)
        {
            redacted = Regex.Replace(redacted, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(firstName)}(?![\p{{L}}\p{{N}}])", placeholder, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }

        return redacted;
    }

    internal static Dictionary<string, string> AliasesFor(IEnumerable<string> fullNames, AiRedactionSession session)
    {
        var groups = fullNames
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Key.Length >= MinimumAliasLength && !CommonWords.Contains(group.Key) && group.Count() == 1);

        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var placeholder = session.Redact(group.Single(), 100);
            if (placeholder.StartsWith("[NAME_", StringComparison.Ordinal))
            {
                aliases[group.Key] = placeholder;
            }
        }

        return aliases;
    }

    /// <summary>Puts the real names and references back into an answer. A token that is not one of the requests given becomes "another request".</summary>
    private static string Finish(string answer, Built built) => Finish(answer, built.Known, built.Session);

    internal static string Finish(string answer, IReadOnlyDictionary<string, Seen> known, AiRedactionSession session) =>
        HandlePattern().Replace(session.Restore(AssistantChecks.BreakList(answer)).Trim(), match => known.TryGetValue(match.Value, out var item) ? item.Reference : "another request");

    [GeneratedRegex(@"\bIT-\d{4,}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    internal static partial Regex ReferencePattern();

    [GeneratedRegex(@"\[REQ_\d{1,3}\]", RegexOptions.CultureInvariant, 1000)]
    internal static partial Regex HandlePattern();

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])", RegexOptions.CultureInvariant)]
    internal static partial Regex WordBreak();
}
