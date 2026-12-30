using System.Globalization;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>
/// The looks the Admin's assistant can ask for (see <see cref="AdminTools"/>). Each one reads the database, limits the rows, works out every
/// figure, turns people and requests into tokens and removes names, addresses and numbers from free text, then hands back plain lines. A
/// look never changes anything, never returns an email address or a password, and never returns more than a few dozen lines, however much
/// matched; when more matched it says how many. A look that is asked wrongly answers with what was wrong, so the model can ask again.
/// </summary>
public sealed class AdminAssistantTools(AppDbContext db, ISettingsService settings, IReportService reports)
{
    public const int MaxLines = 70;
    public const int DefaultLimit = 12;
    public const int MostRows = 25;
    private const int TitleLength = 150;
    private const int TextLength = 350;
    private const int MostConversation = 20;
    private const int MostHistory = 20;

    /// <summary>A look asked in a way the code cannot carry out. The message says what to change and goes back to the model.</summary>
    private sealed class LookException(string message) : Exception(message);

    public async Task<AdminToolResult> RunAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var asked = Describe(call);
        try
        {
            IReadOnlyList<string> lines = call.Name switch
            {
                "requests" => await RequestsAsync(call, context, now, cancellationToken),
                "request" => await RequestAsync(call, context, now, cancellationToken),
                "person" => await PersonAsync(call, context, now, cancellationToken),
                "users" => await UsersAsync(call, context, now, cancellationToken),
                "routing" => await RoutingAsync(call, context, cancellationToken),
                "catalogue" => await CatalogueAsync(call, now, cancellationToken),
                "approvals" => await ApprovalsAsync(call, context, now, cancellationToken),
                "report" => await ReportAsync(call, context, now, cancellationToken),
                "ratings" => await RatingsAsync(call, context, now, cancellationToken),
                "audit" => await AuditAsync(call, context, now, cancellationToken),
                "settings" => await SettingsAsync(call, cancellationToken),
                _ => throw new LookException($"There is no look called {call.Name}."),
            };
            return new AdminToolResult(call.Name, asked, Cap(lines));
        }
        catch (LookException exception)
        {
            return new AdminToolResult(call.Name, asked, [$"That look could not be carried out: {exception.Message}"]);
        }
    }

    /// <summary>What was asked, in a short line the model and the Admin can both read.</summary>
    public static string Describe(AdminToolCall call) =>
        call.Args.Count == 0 ? call.Name : $"{call.Name}: {string.Join("; ", call.Args.Select(arg => $"{arg.Key} {arg.Value}"))}";

    private static IReadOnlyList<string> Cap(IReadOnlyList<string> lines) =>
        lines.Count <= MaxLines ? lines : [.. lines.Take(MaxLines), $"({(lines.Count - MaxLines).ToString(CultureInfo.InvariantCulture)} more lines are not shown)"];

    // ---------------------------------------------------------------- requests

    private async Task<IReadOnlyList<string>> RequestsAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IQueryable<Request> query = db.Requests.AsNoTracking();
        var filters = new List<string>();

        if (Arg(call, "status") is { } status)
        {
            query = status.ToLowerInvariant() switch
            {
                "open" => query.Where(request => request.Status != RequestStatus.Resolved),
                "new" => query.Where(request => request.Status == RequestStatus.New),
                "inprogress" => query.Where(request => request.Status == RequestStatus.InProgress),
                "onhold" => query.Where(request => request.Status == RequestStatus.BlockedWaitingForApproval),
                "resolved" => query.Where(request => request.Status == RequestStatus.Resolved),
                _ => throw new LookException("status must be New, InProgress, OnHold, Resolved or Open."),
            };
            filters.Add($"status {status}");
        }

        if (Arg(call, "hold") is { } hold)
        {
            if (!Enum.TryParse<HoldReason>(hold, true, out var reason) || !Enum.IsDefined(reason))
            {
                throw new LookException("hold must be Approval, Information or ThirdParty.");
            }

            query = query.Where(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == reason);
            filters.Add($"on hold for {reason}");
        }

        if (Arg(call, "priority") is { } priorityText)
        {
            if (!Enum.TryParse<Priority>(priorityText, true, out var priority) || !Enum.IsDefined(priority))
            {
                throw new LookException("priority must be Critical, High, Medium or Low.");
            }

            query = query.Where(request => request.Priority == priority);
            filters.Add($"priority {priority}");
        }

        if (Arg(call, "assignee") is { } assignee)
        {
            if (string.Equals(assignee, "none", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(request => request.AssigneeId == null);
                filters.Add("no Assignee");
            }
            else
            {
                var id = PersonId(context, assignee);
                query = query.Where(request => request.AssigneeId == id);
                filters.Add($"assigned to {assignee}");
            }
        }

        if (Arg(call, "requester") is { } requester)
        {
            var id = PersonId(context, requester);
            query = query.Where(request => request.RequesterId == id);
            filters.Add($"raised by {requester}");
        }

        if (Arg(call, "reply") is { } reply)
        {
            query = reply.ToLowerInvariant() switch
            {
                "awaited" => query.Where(RequesterReplies.IsAwaited(db)),
                "answered" => query.Where(RequesterReplies.HasReplied(db)),
                _ => throw new LookException("reply must be Awaited or Answered."),
            };
            filters.Add(reply.Equals("answered", StringComparison.OrdinalIgnoreCase) ? "on hold although the Requester has answered" : "waiting for the Requester's answer");
        }

        if (Arg(call, "reassignAsked") is { } reassignAsked && reassignAsked.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(request => db.ReassignAsks.Any(ask => ask.RequestId == request.Id && ask.Outcome == ReassignAskOutcome.Pending));
            filters.Add("the Assignee asks to hand it over");
        }

        if (Arg(call, "subCategory") is { } subCategory)
        {
            var id = context.SubCategoryId(subCategory) ?? throw new LookException($"there is no sub-category called {subCategory}.");
            query = query.Where(request => request.SubCategoryId == id);
            filters.Add($"sub-category {subCategory}");
        }

        if (Arg(call, "sla") is { } sla)
        {
            query = sla.ToLowerInvariant() switch
            {
                "overdue" => query.Where(request => request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now),
                "atrisk" => query.Where(request => request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
                _ => throw new LookException("sla must be Overdue or AtRisk."),
            };
            filters.Add(sla);
        }

        if (Number(call, "olderThanDays", 1, 3650) is { } older)
        {
            var before = now.AddDays(-older);
            query = query.Where(request => request.CreatedAt < before);
            filters.Add($"created more than {older.ToString(CultureInfo.InvariantCulture)} days ago");
        }

        if (Number(call, "createdWithinDays", 1, 3650) is { } created)
        {
            var since = now.AddDays(-created);
            query = query.Where(request => request.CreatedAt >= since);
            filters.Add($"created in the last {created.ToString(CultureInfo.InvariantCulture)} days");
        }

        if (Number(call, "resolvedWithinDays", 1, 3650) is { } resolved)
        {
            var since = now.AddDays(-resolved);
            query = query.Where(request => request.Status == RequestStatus.Resolved && request.ResolvedAt >= since);
            filters.Add($"resolved in the last {resolved.ToString(CultureInfo.InvariantCulture)} days");
        }

        if (Arg(call, "search") is { } search)
        {
            query = query.Where(request => request.Title.Contains(search));
            filters.Add($"title contains \"{context.Session.Redact(search, 60)}\"");
        }

        if (Arg(call, "reopened") is { } reopened && reopened.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(request => request.ReopenCount > 0);
            filters.Add("reopened before");
        }

        var limit = Number(call, "limit", 1, MostRows) ?? DefaultLimit;
        var sort = (Arg(call, "sort") ?? "urgent").ToLowerInvariant();
        if (sort is not ("urgent" or "oldest" or "newest"))
        {
            throw new LookException("sort must be urgent, oldest or newest.");
        }

        var total = await query.CountAsync(cancellationToken);
        var lines = new List<string>
        {
            $"{Plural(total, "request matches", "requests match")}{(filters.Count == 0 ? " (no filter)" : $" ({string.Join(", ", filters)})")}.",
        };
        if (total == 0)
        {
            return lines;
        }

        // How the matches spread, so the answer can say where the weight is without listing everything.
        var byAssignee = await query.GroupBy(request => request.AssigneeId).Select(group => new { Id = group.Key, Count = group.Count() }).OrderByDescending(row => row.Count).Take(8).ToListAsync(cancellationToken);
        var assigneeIds = byAssignee.Where(row => row.Id != null).Select(row => row.Id!.Value).ToList();
        var assigneeNames = await db.Users.AsNoTracking().Where(user => assigneeIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.FullName, cancellationToken);
        lines.Add("By Assignee: " + string.Join(", ", byAssignee.Select(row => $"{(row.Id is { } id && assigneeNames.TryGetValue(id, out var name) ? context.Person(id, name) : "none")} {row.Count.ToString(CultureInfo.InvariantCulture)}")) + ".");

        var bySub = await query.GroupBy(request => request.SubCategoryId).Select(group => new { Id = group.Key, Count = group.Count() }).OrderByDescending(row => row.Count).Take(6).ToListAsync(cancellationToken);
        var subNames = await db.SubCategories.AsNoTracking().ToDictionaryAsync(sub => sub.Id, sub => sub.Name, cancellationToken);
        lines.Add("By sub-category: " + string.Join(", ", bySub.Select(row => $"{subNames.GetValueOrDefault(row.Id, "?")} {row.Count.ToString(CultureInfo.InvariantCulture)}")) + ".");

        var byPriority = await query.GroupBy(request => request.Priority).Select(group => new { Priority = group.Key, Count = group.Count() }).ToListAsync(cancellationToken);
        lines.Add("By priority: " + string.Join(", ", byPriority.OrderByDescending(row => row.Priority).Select(row => $"{row.Priority} {row.Count.ToString(CultureInfo.InvariantCulture)}")) + ".");

        IQueryable<Request> listed = query.Include(request => request.SubCategory).Include(request => request.Requester).Include(request => request.Assignee);
        listed = sort switch
        {
            "oldest" => listed.OrderBy(request => request.CreatedAt).ThenBy(request => request.Id),
            "newest" => listed.OrderByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            _ => listed.OrderBy(request => request.Status == RequestStatus.Resolved ? 1 : 0).ThenBy(request => request.SlaDueAt == null ? 1 : 0).ThenBy(request => request.SlaDueAt).ThenBy(request => request.Id),
        };

        var rows = await listed.Take(limit).ToListAsync(cancellationToken);
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var states = await StatesAsync(rows.Select(request => request.Id).ToList(), cancellationToken);
        lines.Add($"Showing {Plural(rows.Count, "request", "requests")}:");
        foreach (var request in rows)
        {
            lines.AddRange(RequestLines(context, request, states, now, atRiskPercent));
        }

        return lines;
    }

    /// <summary>What a request does not hold itself: whether the Requester has answered a hold, and its Assignee's open ask to hand it over.</summary>
    private sealed record RequestStates(IReadOnlySet<int> Replied, IReadOnlyDictionary<int, ReassignAsk> Asks);

    private async Task<RequestStates> StatesAsync(List<int> ids, CancellationToken cancellationToken)
    {
        var replied = await db.Requests.AsNoTracking().Where(request => ids.Contains(request.Id)).Where(RequesterReplies.HasReplied(db)).Select(request => request.Id).ToListAsync(cancellationToken);
        var asks = await db.ReassignAsks.AsNoTracking().Where(ask => ids.Contains(ask.RequestId) && ask.Outcome == ReassignAskOutcome.Pending).ToListAsync(cancellationToken);
        return new RequestStates(replied.ToHashSet(), asks.ToDictionary(ask => ask.RequestId));
    }

    /// <summary>A request as a few lines: what the code knows about it, its title, and why its Assignee asks to hand it over when they do.</summary>
    private static IEnumerable<string> RequestLines(AdminAssistantContext context, Request request, RequestStates states, DateTimeOffset now, int atRiskPercent)
    {
        var sla = SlaCalculator.Evaluate(request, now, atRiskPercent);
        var minutes = sla.State is SlaState.Paused ? (int?)null : sla.RemainingMinutes;
        var due = request.Status == RequestStatus.Resolved
            ? (request.ResolutionType == ResolutionType.RejectedByApprover ? "closed by a rejected approval" : sla.State == SlaState.Met ? "resolved within its target" : "resolved after its target")
            : AssistantService.DueText(sla, minutes);
        var token = context.Request(request, sla, due);

        var facts = new List<string>
        {
            request.Priority.ToString(),
            StatusTransitions.Label(request.Status, request.HoldReason) + HoldText(request, states.Replied),
            due,
            $"sub-category: {request.SubCategory?.Name ?? "?"}",
            $"requester {(request.Requester is null ? "?" : context.Person(request.Requester.Id, request.Requester.FullName))}",
            request.Assignee is null ? "no Assignee" : $"assignee {context.Person(request.Assignee.Id, request.Assignee.FullName)}",
            $"created {AssistantService.Local(request.CreatedAt, context.Offset)}",
            $"last change {AssistantService.Local(request.UpdatedAt, context.Offset)}",
        };
        if (request.ResolvedAt is { } resolvedAt)
        {
            facts.Add($"resolved {AssistantService.Local(resolvedAt, context.Offset)}");
        }

        if (request.ReopenCount > 0)
        {
            facts.Add($"reopened {request.ReopenCount.ToString(CultureInfo.InvariantCulture)} time(s)");
        }

        if (request.SubCategory?.IsOutage == true)
        {
            facts.Add("part of an outage");
        }

        yield return $"{token} {string.Join(" | ", facts)}";
        yield return $"  title: {context.Session.Redact(request.Title, TitleLength)}";
        if (states.Asks.TryGetValue(request.Id, out var ask))
        {
            yield return $"  its Assignee asks for it to go to someone else since {AssistantService.Local(ask.AskedAt, context.Offset)}: {context.Session.Redact(ask.Reason, 200).Replace('\n', ' ')}";
        }
    }

    /// <summary>What a hold waits for, in brackets. The label of an approval hold already says it.</summary>
    private static string HoldText(Request request, IReadOnlySet<int> replied) => request.Status != RequestStatus.BlockedWaitingForApproval
        ? string.Empty
        : request.HoldReason switch
        {
            HoldReason.Information => replied.Contains(request.Id) ? " (the Requester has answered, so its Assignee can go on)" : " (waiting for the Requester's answer)",
            HoldReason.ThirdParty => " (waiting for a third party)",
            _ => string.Empty,
        };

    private async Task<IReadOnlyList<string>> RequestAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = Arg(call, "request") ?? throw new LookException("give the request token, such as [REQ_3].");
        if (!context.TryRequestId(token, out var id))
        {
            throw new LookException($"{token} is not a request you were given.");
        }

        var request = await db.Requests.AsNoTracking()
            .Include(item => item.SubCategory)
            .Include(item => item.Requester)
            .Include(item => item.Assignee)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new LookException($"{token} no longer exists.");

        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var lines = RequestLines(context, request, await StatesAsync([id], cancellationToken), now, atRiskPercent).ToList();
        lines.Add($"  SLA target {AssistantAttention.Duration(request.SlaTargetMinutes)}, used {AssistantAttention.Duration(request.SlaConsumedSeconds / 60)}.");
        if (request.AssignedAt is { } assigned)
        {
            lines.Add($"  assigned {AssistantService.Local(assigned, context.Offset)}");
        }

        lines.Add($"  description: {context.Session.Redact(request.Description, 600).Replace('\n', ' ')}");

        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.AssetTag))
        {
            details.Add($"asset {context.Session.Redact(request.AssetTag, 40)}");
        }

        if (request.DeviceType is { } device)
        {
            details.Add($"device {device}");
        }

        if (!string.IsNullOrWhiteSpace(request.TargetSystem))
        {
            details.Add($"system {context.Session.Redact(request.TargetSystem, 100)}");
        }

        if (request.VpnStartDate is { } start)
        {
            details.Add($"VPN from {start:yyyy-MM-dd} for {request.VpnDurationMonths?.ToString(CultureInfo.InvariantCulture) ?? "?"} month(s)");
        }

        if (request.VpnExpiryDate is { } expiry)
        {
            details.Add($"VPN expires {expiry:yyyy-MM-dd}");
        }

        if (!string.IsNullOrWhiteSpace(request.VpnReason))
        {
            details.Add($"VPN needed for: {context.Session.Redact(request.VpnReason, 300).Replace('\n', ' ')}");
        }

        var files = await db.Attachments.CountAsync(attachment => attachment.RequestId == id, cancellationToken);
        if (files > 0)
        {
            details.Add(Plural(files, "file attached", "files attached"));
        }

        if (details.Count > 0)
        {
            lines.Add($"  details: {string.Join("; ", details)}");
        }

        var approvals = await db.RequestApprovals.AsNoTracking().Include(approval => approval.Approver).Where(approval => approval.RequestId == id).OrderBy(approval => approval.RequestedAt).ToListAsync(cancellationToken);
        foreach (var approval in approvals)
        {
            lines.Add(
                $"  approval: {(approval.Kind == ApprovalKind.AssigneeHold ? "asked by the Assignee" : "needed by the sub-category")}, approver {(approval.Approver is null ? "?" : context.Person(approval.Approver.Id, approval.Approver.FullName))}, "
                + $"{approval.Decision}{(approval.DecidedAt is { } decided ? " " + AssistantService.Local(decided, context.Offset) : $", waiting since {AssistantService.Local(approval.RequestedAt, context.Offset)}")}"
                + (string.IsNullOrWhiteSpace(approval.RequestNote) ? string.Empty : $", asked because: {context.Session.Redact(approval.RequestNote, 200).Replace('\n', ' ')}")
                + (string.IsNullOrWhiteSpace(approval.DecisionReason) ? string.Empty : $", {(approval.Decision == ApprovalDecision.Approved ? "note" : "reason")}: {context.Session.Redact(approval.DecisionReason, 200)}"));
        }

        var rating = await db.RequestRatings.AsNoTracking().FirstOrDefaultAsync(item => item.RequestId == id, cancellationToken);
        if (rating is not null)
        {
            lines.Add($"  rating: {rating.Score.ToString(CultureInfo.InvariantCulture)} of 5{(string.IsNullOrWhiteSpace(rating.Comment) ? string.Empty : $", \"{context.Session.Redact(rating.Comment, 250)}\"")}");
        }

        var comments = (await db.RequestComments.AsNoTracking().Include(comment => comment.Author)
                .Where(comment => comment.RequestId == id)
                .OrderByDescending(comment => comment.CreatedAt).ThenByDescending(comment => comment.Id)
                .Take(MostConversation)
                .ToListAsync(cancellationToken))
            .OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id)
            .ToList();
        lines.Add($"Conversation, oldest first (the last {Plural(comments.Count, "message", "messages")}):");
        foreach (var comment in comments)
        {
            var voice = comment.IsInternal ? "internal note" : comment.AuthorId == request.RequesterId ? "requester" : "support";
            var author = comment.Author is null ? "?" : context.Person(comment.Author.Id, comment.Author.FullName);
            lines.Add($"  {AssistantService.Local(comment.CreatedAt, context.Offset)} {voice} {author}{(AiWords.About(comment.Kind, comment.HoldReason) is { } about ? $" ({about})" : string.Empty)}: {context.Session.Redact(comment.Body, TextLength).Replace('\n', ' ')}");
        }

        var history = (await db.RequestHistories.AsNoTracking().Include(entry => entry.ActorUser)
                .Where(entry => entry.RequestId == id)
                .OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id)
                .Take(MostHistory)
                .ToListAsync(cancellationToken))
            .OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id)
            .ToList();
        lines.Add("What happened to it, oldest first:");
        foreach (var entry in history)
        {
            var who = entry.ActorUser is null ? "the system" : context.Person(entry.ActorUser.Id, entry.ActorUser.FullName);
            lines.Add($"  {AssistantService.Local(entry.CreatedAt, context.Offset)} by {who}: {AiWords.Event(entry, context.Session.Redact)}");
        }

        return lines;
    }

    // ---------------------------------------------------------------- people

    private async Task<IReadOnlyList<string>> PersonAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = Arg(call, "who") ?? throw new LookException("give a person token, such as [NAME_2].");
        var id = PersonId(context, token);

        var person = await (
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            where user.Id == id
            select new { user.Id, user.FullName, Role = role.Name!, user.Department, user.IsActive, user.IsAvailable, user.ReportingManagerId, user.LockoutEnd, user.LockoutEnabled, user.LastAssignedAt, user.CreatedAt, user.MustChangePassword })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new LookException($"{token} no longer exists.");

        var manager = person.ReportingManagerId is { } managerId
            ? await db.Users.AsNoTracking().Where(user => user.Id == managerId).Select(user => user.FullName).FirstOrDefaultAsync(cancellationToken)
            : null;
        var locked = person.LockoutEnabled && person.LockoutEnd > now;

        var lines = new List<string>
        {
            $"{token} {person.Role} | {(person.IsActive ? "active" : "inactive")} | {(person.IsAvailable ? "available" : "not available")}"
                + (locked ? $" | locked until {AssistantService.Local(person.LockoutEnd!.Value, context.Offset)}" : string.Empty)
                + (person.MustChangePassword ? " | has not chosen their own password yet" : string.Empty)
                + (string.IsNullOrWhiteSpace(person.Department) ? string.Empty : $" | department {context.Session.Redact(person.Department, 60)}")
                + (manager is null ? " | no reporting manager" : $" | reports to {context.Person(person.ReportingManagerId!.Value, manager)}")
                + $" | account created {AssistantService.Local(person.CreatedAt, context.Offset)}"
                + (person.LastAssignedAt is { } lastAssigned ? $" | last given a request {AssistantService.Local(lastAssigned, context.Offset)}" : string.Empty),
        };

        var work = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId == id && request.Status != RequestStatus.Resolved)
            .GroupBy(request => new { request.Status, request.HoldReason })
            .Select(group => new { group.Key.Status, group.Key.HoldReason, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var overdue = await db.Requests.CountAsync(request => request.AssigneeId == id && request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now, cancellationToken);
        var atRisk = await db.Requests.CountAsync(request => request.AssigneeId == id && request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now, cancellationToken);
        lines.Add(work.Count == 0
            ? "Holds no open requests."
            : $"Holds {work.Sum(row => row.Count).ToString(CultureInfo.InvariantCulture)} open: {string.Join(", ", work.OrderByDescending(row => row.Count).Select(row => $"{StatusTransitions.Label(row.Status, row.HoldReason)} {row.Count.ToString(CultureInfo.InvariantCulture)}"))}; overdue {overdue.ToString(CultureInfo.InvariantCulture)}; at risk {atRisk.ToString(CultureInfo.InvariantCulture)}.");

        var replied = await db.Requests.Where(request => request.AssigneeId == id).Where(RequesterReplies.HasReplied(db)).CountAsync(cancellationToken);
        if (replied > 0)
        {
            lines.Add($"{Plural(replied, "of them is", "of them are")} still on hold although the Requester has answered.");
        }

        var asks = await db.ReassignAsks.CountAsync(ask => ask.Request!.AssigneeId == id && ask.Outcome == ReassignAskOutcome.Pending, cancellationToken);
        if (asks > 0)
        {
            lines.Add($"Asks for {Plural(asks, "request", "requests")} to go to someone else.");
        }

        var handled = await db.AssigneeSubCategories.AsNoTracking().Where(link => link.AssigneeId == id).Select(link => link.SubCategory!.Name).OrderBy(name => name).ToListAsync(cancellationToken);
        if (person.Role == Roles.Assignee)
        {
            lines.Add(handled.Count == 0 ? "Is linked to no sub-category, so is never given a request automatically." : $"Handles: {string.Join(", ", handled)}.");
        }

        var since30 = now.AddDays(-30);
        var resolvedRows = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId == id && request.Status == RequestStatus.Resolved && request.ResolvedAt >= since30)
            .Select(request => new { request.CreatedAt, ResolvedAt = request.ResolvedAt!.Value })
            .ToListAsync(cancellationToken);
        if (resolvedRows.Count > 0)
        {
            var hours = resolvedRows.Average(row => (row.ResolvedAt - row.CreatedAt).TotalHours);
            lines.Add($"Resolved {resolvedRows.Count.ToString(CultureInfo.InvariantCulture)} in the last 30 days, on average {Math.Round(hours, 1).ToString(CultureInfo.InvariantCulture)} hours after they were raised.");
        }

        var ratings = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.Request!.AssigneeId == id && rating.RatedAt >= now.AddDays(-90))
            .OrderBy(rating => rating.Score).ThenByDescending(rating => rating.RatedAt)
            .Select(rating => new { rating.Score, rating.Comment, rating.RatedAt })
            .ToListAsync(cancellationToken);
        if (ratings.Count > 0)
        {
            lines.Add($"Rated {ratings.Count.ToString(CultureInfo.InvariantCulture)} time(s) in the last 90 days, on average {Math.Round(ratings.Average(rating => (double)rating.Score), 1).ToString("0.0", CultureInfo.InvariantCulture)} of 5.");
            foreach (var rating in ratings.Where(rating => !string.IsNullOrWhiteSpace(rating.Comment)).Take(4))
            {
                lines.Add($"  {rating.Score.ToString(CultureInfo.InvariantCulture)} of 5: {context.Session.Redact(rating.Comment, 250).Replace('\n', ' ')}");
            }
        }

        var raised = await db.Requests.CountAsync(request => request.RequesterId == id && request.CreatedAt >= since30, cancellationToken);
        if (raised > 0)
        {
            lines.Add($"Raised {raised.ToString(CultureInfo.InvariantCulture)} request(s) in the last 30 days.");
        }

        var changes = await db.AuditEntries.AsNoTracking().Include(entry => entry.Actor)
            .Where(entry => entry.TargetUserId == id)
            .OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id)
            .Take(5)
            .ToListAsync(cancellationToken);
        foreach (var change in changes)
        {
            lines.Add($"Audit: {AssistantService.Local(change.CreatedAt, context.Offset)} {AssistantService.WordBreak().Replace(change.Action, " ").ToLowerInvariant()} by {(change.Actor is null ? "the system" : context.Person(change.Actor.Id, change.Actor.FullName))}");
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> UsersAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var query =
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            select new { user.Id, user.FullName, user.Email, user.Department, Role = role.Name!, user.IsActive, user.IsAvailable, user.ReportingManagerId, user.LockoutEnd, user.LockoutEnabled, user.MustChangePassword };
        var filters = new List<string>();

        if (Arg(call, "role") is { } roleText)
        {
            var wanted = AdminLinks.Roles.FirstOrDefault(item => string.Equals(item, roleText, StringComparison.OrdinalIgnoreCase)) ?? throw new LookException("role must be Requester, Assignee or Admin.");
            query = query.Where(user => user.Role == wanted);
            filters.Add(wanted);
        }

        if (Arg(call, "state") is { } state)
        {
            query = state.ToLowerInvariant() switch
            {
                "active" => query.Where(user => user.IsActive),
                "inactive" => query.Where(user => !user.IsActive),
                "locked" => query.Where(user => user.LockoutEnabled && user.LockoutEnd > now),
                "unavailable" => query.Where(user => user.Role == Roles.Assignee && !user.IsAvailable),
                "temporarypassword" => query.Where(user => user.IsActive && user.MustChangePassword),
                _ => throw new LookException("state must be active, inactive, locked, unavailable or temporaryPassword."),
            };
            filters.Add(state);
        }

        if (Arg(call, "noManager") is { } noManager && noManager.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(user => user.ReportingManagerId == null && user.Role == Roles.Requester);
            filters.Add("a Requester with no reporting manager");
        }

        if (Arg(call, "search") is { } search)
        {
            if (AdminTokens.IsPerson(search))
            {
                var id = PersonId(context, search);
                query = query.Where(user => user.Id == id);
            }
            else
            {
                query = query.Where(user => user.FullName.Contains(search) || (user.Email != null && user.Email.Contains(search)) || (user.Department != null && user.Department.Contains(search)));
            }

            filters.Add($"matching \"{context.Session.Redact(search, 60)}\"");
        }

        var total = await query.CountAsync(cancellationToken);
        var byRole = await query.GroupBy(user => user.Role).Select(group => new { Role = group.Key, Count = group.Count() }).ToListAsync(cancellationToken);
        var lines = new List<string>
        {
            $"{Plural(total, "user matches", "users match")}{(filters.Count == 0 ? " (no filter)" : $" ({string.Join(", ", filters)})")}"
                + (byRole.Count == 0 ? "." : $": {string.Join(", ", byRole.OrderBy(row => row.Role).Select(row => $"{row.Role} {row.Count.ToString(CultureInfo.InvariantCulture)}"))}."),
        };

        var limit = Number(call, "limit", 1, MostRows) ?? DefaultLimit;
        var rows = await query.OrderBy(user => user.FullName).Take(limit).ToListAsync(cancellationToken);
        var managerIds = rows.Where(row => row.ReportingManagerId != null).Select(row => row.ReportingManagerId!.Value).Distinct().ToList();
        var managers = await db.Users.AsNoTracking().Where(user => managerIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.FullName, cancellationToken);

        foreach (var row in rows)
        {
            var locked = row.LockoutEnabled && row.LockoutEnd > now;
            lines.Add(
                $"{context.Person(row.Id, row.FullName)} {row.Role} | {(row.IsActive ? "active" : "inactive")}"
                + (row.Role == Roles.Assignee ? $" | {(row.IsAvailable ? "available" : "not available")}" : string.Empty)
                + (locked ? " | locked" : string.Empty)
                + (row.MustChangePassword ? " | has not chosen their own password yet" : string.Empty)
                + (string.IsNullOrWhiteSpace(row.Department) ? string.Empty : $" | {context.Session.Redact(row.Department, 60)}")
                + (row.ReportingManagerId is { } managerId && managers.TryGetValue(managerId, out var manager) ? $" | reports to {context.Person(managerId, manager)}" : " | no reporting manager"));
        }

        return lines;
    }

    // ---------------------------------------------------------------- routing and catalogue

    private async Task<IReadOnlyList<string>> RoutingAsync(AdminToolCall call, AdminAssistantContext context, CancellationToken cancellationToken)
    {
        var subCategories = db.SubCategories.AsNoTracking().Where(sub => sub.IsActive);
        if (Arg(call, "subCategory") is { } name)
        {
            var id = context.SubCategoryId(name) ?? throw new LookException($"there is no sub-category called {name}.");
            subCategories = subCategories.Where(sub => sub.Id == id);
        }

        var subs = await subCategories.OrderBy(sub => sub.SortOrder).Select(sub => new { sub.Id, sub.Name }).ToListAsync(cancellationToken);
        var links = await (
            from link in db.AssigneeSubCategories.AsNoTracking()
            join user in db.Users.AsNoTracking() on link.AssigneeId equals user.Id
            select new { link.SubCategoryId, user.Id, user.FullName, user.IsActive, user.IsAvailable })
            .ToListAsync(cancellationToken);
        var open = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId != null && request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.AssigneeId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Id, row => row.Count, cancellationToken);
        var queue = await db.Requests.AsNoTracking()
            .Where(request => request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { Id = group.Key, Open = group.Count(), Unassigned = group.Count(request => request.AssigneeId == null) })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var lines = new List<string>
        {
            "A new request goes to the available, active Assignee linked to its sub-category with the fewest open requests; a tie goes to whoever was given a request longest ago. With nobody available it stays New and unassigned and the Admins are emailed.",
        };
        foreach (var sub in subs)
        {
            var linked = links.Where(link => link.SubCategoryId == sub.Id).OrderBy(link => link.FullName, StringComparer.OrdinalIgnoreCase).ToList();
            queue.TryGetValue(sub.Id, out var counts);
            var taking = linked.Count(link => link.IsActive && link.IsAvailable);
            lines.Add(
                $"{sub.Name}: open {(counts?.Open ?? 0).ToString(CultureInfo.InvariantCulture)} (unassigned {(counts?.Unassigned ?? 0).ToString(CultureInfo.InvariantCulture)}) | can take new requests: {taking.ToString(CultureInfo.InvariantCulture)} of {linked.Count.ToString(CultureInfo.InvariantCulture)} linked"
                + (taking == 0 ? " (NOBODY CAN TAKE NEW REQUESTS)" : string.Empty));
            foreach (var link in linked)
            {
                lines.Add($"  {context.Person(link.Id, link.FullName)} {(link.IsActive ? "active" : "inactive")}, {(link.IsAvailable ? "available" : "not available")}, open {open.GetValueOrDefault(link.Id).ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> CatalogueAsync(AdminToolCall call, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IQueryable<SubCategory> query = db.SubCategories.AsNoTracking().Include(sub => sub.Category);
        var name = Arg(call, "subCategory");
        if (name is not null)
        {
            query = query.Where(sub => sub.Name == name);
        }

        var subs = await query.OrderBy(sub => sub.SortOrder).ToListAsync(cancellationToken);
        var since = now.AddDays(-30);
        var raised = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= since)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Id, row => row.Count, cancellationToken);

        var lines = new List<string> { Plural(subs.Count, "sub-category", "sub-categories") + (name is null ? string.Empty : $" called {name}") + "." };
        foreach (var sub in subs)
        {
            var form = new List<string>();
            if (sub.AssetTagRule != FieldRule.Hidden)
            {
                form.Add($"asset tag {sub.AssetTagRule.ToString().ToLowerInvariant()}");
            }

            if (sub.DeviceTypeRule != FieldRule.Hidden)
            {
                form.Add($"device type {sub.DeviceTypeRule.ToString().ToLowerInvariant()}");
            }

            if (sub.RequiresTargetSystem)
            {
                form.Add("target system required");
            }

            if (sub.RequiresVpnDetails)
            {
                form.Add("VPN details required");
            }

            lines.Add(
                $"{sub.Name} ({sub.Category?.Name ?? "?"}) | {(sub.IsActive ? "active" : "inactive")} | default priority {sub.DefaultPriority} (target {AssistantAttention.Duration(settings.GetSlaTargetMinutes(sub.DefaultPriority))}), minimum {sub.MinimumPriority} | "
                + $"{(sub.RequiresApproval ? "needs approval" : "no approval")}{(sub.IsOutage ? " | outage" : string.Empty)} | raised in 30 days {raised.GetValueOrDefault(sub.Id).ToString(CultureInfo.InvariantCulture)}"
                + (form.Count == 0 ? string.Empty : $" | form: {string.Join(", ", form)}"));
        }

        return lines;
    }

    // ---------------------------------------------------------------- approvals, reports, ratings, audit, settings

    private async Task<IReadOnlyList<string>> ApprovalsAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var state = (Arg(call, "state") ?? "pending").ToLowerInvariant();
        if (state is not ("pending" or "decided"))
        {
            throw new LookException("state must be pending or decided.");
        }

        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var lines = new List<string>();

        if (state == "pending")
        {
            var pending = await db.RequestApprovals.AsNoTracking()
                .Include(approval => approval.Approver)
                .Include(approval => approval.Request).ThenInclude(request => request!.SubCategory)
                .Where(approval => approval.Decision == ApprovalDecision.Pending)
                .OrderBy(approval => approval.RequestedAt)
                .Take(MostRows)
                .ToListAsync(cancellationToken);
            var total = await db.RequestApprovals.CountAsync(approval => approval.Decision == ApprovalDecision.Pending, cancellationToken);
            lines.Add($"{Plural(total, "approval is", "approvals are")} waiting for a decision{(total > pending.Count ? $" (the {pending.Count.ToString(CultureInfo.InvariantCulture)} oldest are listed)" : string.Empty)}.");
            foreach (var approval in pending.Where(approval => approval.Request is not null))
            {
                var request = approval.Request!;
                var sla = SlaCalculator.Evaluate(request, now, atRiskPercent);
                var token = context.Request(request, sla, "waiting for an approval");
                var tooLong = ApprovalReminderService.DueAt(approval.RequestedAt, settings) <= now;
                lines.Add(
                    $"{token} approver {(approval.Approver is null ? "?" : context.Person(approval.Approver.Id, approval.Approver.FullName))} "
                    + $"({(approval.ApproverType == ApproverType.ReportingManager ? "the requester's reporting manager" : "an Admin")}) | "
                    + $"{(approval.Kind == ApprovalKind.AssigneeHold ? "asked by the Assignee" : "needed by the sub-category")} | waiting since {AssistantService.Local(approval.RequestedAt, context.Offset)}"
                    + (tooLong ? " | WAITING TOO LONG" : string.Empty));
                lines.Add($"  title: {context.Session.Redact(request.Title, TitleLength)}");
                if ((approval.RequestNote ?? request.VpnReason) is { Length: > 0 } why)
                {
                    lines.Add($"  asked because: {context.Session.Redact(why, 200).Replace('\n', ' ')}");
                }
            }

            return lines;
        }

        var days = Number(call, "days", 1, 90) ?? 14;
        var since = now.AddDays(-days);
        var decided = await db.RequestApprovals.AsNoTracking()
            .Include(approval => approval.DecidedBy)
            .Include(approval => approval.Request)
            .Where(approval => approval.Decision != ApprovalDecision.Pending && approval.DecidedAt >= since)
            .OrderByDescending(approval => approval.DecidedAt)
            .ToListAsync(cancellationToken);
        lines.Add($"In the last {days.ToString(CultureInfo.InvariantCulture)} days {decided.Count(approval => approval.Decision == ApprovalDecision.Approved).ToString(CultureInfo.InvariantCulture)} approvals were approved and {decided.Count(approval => approval.Decision == ApprovalDecision.Rejected).ToString(CultureInfo.InvariantCulture)} rejected.");
        foreach (var approval in decided.Where(approval => approval.Request is not null).Take(12))
        {
            var request = approval.Request!;
            var token = context.Request(request, SlaCalculator.Evaluate(request, now, atRiskPercent), approval.Decision.ToString());
            lines.Add(
                $"{token} {approval.Decision} {AssistantService.Local(approval.DecidedAt!.Value, context.Offset)} by {(approval.DecidedBy is null ? "?" : context.Person(approval.DecidedBy.Id, approval.DecidedBy.FullName))}"
                + (string.IsNullOrWhiteSpace(approval.DecisionReason) ? string.Empty : $", {(approval.Decision == ApprovalDecision.Approved ? "note" : "reason")}: {context.Session.Redact(approval.DecisionReason, 150)}"));
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> ReportAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var days = Number(call, "days", 1, 90) ?? 7;
        var to = DateOnly.FromDateTime(now.UtcDateTime);
        var from = to.AddDays(-(days - 1));
        var report = await reports.GetVolumesAsync(new VolumeReportQuery { From = from, To = to }, cancellationToken);
        var before = report.Previous;

        static string Hours(int? minutes) => minutes is { } value ? $"{Math.Round(value / 60.0, 1).ToString("0.0", CultureInfo.InvariantCulture)} hours" : "no data";
        static string Percent(int? value) => value is { } percent ? $"{percent.ToString(CultureInfo.InvariantCulture)}%" : "no data";
        static string Satisfaction(double? average, int count) => average is { } value ? $"{value.ToString("0.0", CultureInfo.InvariantCulture)} of 5 from {count.ToString(CultureInfo.InvariantCulture)} rating(s)" : "no ratings";
        string Days(int count) => count.ToString(CultureInfo.InvariantCulture);

        var lines = new List<string>
        {
            $"The last {Days(days)} days ({from:yyyy-MM-dd} to {to:yyyy-MM-dd}) beside the {Days(days)} days before ({before.From:yyyy-MM-dd} to {before.To:yyyy-MM-dd}):",
            $"raised {Days(report.Created)} (before {Days(before.Created)})",
            $"resolved {Days(report.Resolved)} (before {Days(before.Resolved)})",
            $"share of the raised requests that are resolved now {Percent(report.CompletionPercent)} (before {Percent(before.CompletionPercent)})",
            $"average time to resolve {Hours(report.AverageResolveMinutes)} (before {Hours(before.AverageResolveMinutes)})",
            $"resolved within the service level target {Percent(report.SlaMetPercent)} (before {Percent(before.SlaMetPercent)})",
            $"satisfaction {Satisfaction(report.SatisfactionAverage, report.SatisfactionCount)} (before {Satisfaction(before.SatisfactionAverage, before.SatisfactionCount)})",
        };

        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var byPriority = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= start)
            .GroupBy(request => request.Priority)
            .Select(group => new { Priority = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        lines.Add("raised by priority: " + (byPriority.Count == 0 ? "none" : string.Join(", ", byPriority.OrderByDescending(row => row.Priority).Select(row => $"{row.Priority} {Days(row.Count)}"))));

        var reopened = await db.RequestHistories.CountAsync(entry => entry.EventType == HistoryEventType.Reopened && entry.CreatedAt >= start, cancellationToken);
        lines.Add($"reopened {Days(reopened)} time(s)");

        lines.Add("by sub-category (raised, resolved of those, average time to resolve):");
        foreach (var sub in report.BySubCategory.OrderByDescending(item => item.Created).Take(8))
        {
            lines.Add($"  {sub.Name}: {Days(sub.Created)} raised, {Days(sub.ResolvedOfCreated)} resolved, {Hours(sub.AverageResolveMinutes)}");
        }

        if (days <= 14)
        {
            lines.Add("per day (raised / resolved): " + string.Join("; ", report.Points.Select(point => $"{point.PeriodStart:MM-dd} {Days(point.Created)}/{Days(point.Resolved)}")));
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> RatingsAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var days = Number(call, "days", 1, 90) ?? 30;
        var since = now.AddDays(-days);
        var query = db.RequestRatings.AsNoTracking().Where(rating => rating.RatedAt >= since);
        var filters = new List<string> { $"the last {days.ToString(CultureInfo.InvariantCulture)} days" };

        if (Arg(call, "assignee") is { } assignee)
        {
            var id = PersonId(context, assignee);
            query = query.Where(rating => rating.Request!.AssigneeId == id);
            filters.Add($"for requests of {assignee}");
        }

        if (Arg(call, "subCategory") is { } subCategory)
        {
            var subCategoryId = context.SubCategoryId(subCategory) ?? throw new LookException($"there is no sub-category called {subCategory}.");
            query = query.Where(rating => rating.Request!.SubCategoryId == subCategoryId);
            filters.Add($"sub-category {subCategory}");
        }

        if (Number(call, "maxScore", 1, 5) is { } max)
        {
            query = query.Where(rating => rating.Score <= max);
            filters.Add($"scores up to {max.ToString(CultureInfo.InvariantCulture)}");
        }

        var total = await query.CountAsync(cancellationToken);
        var lines = new List<string> { $"{Plural(total, "rating", "ratings")} ({string.Join(", ", filters)})." };
        if (total == 0)
        {
            return lines;
        }

        var average = await query.AverageAsync(rating => (double)rating.Score, cancellationToken);
        lines.Add($"Average {Math.Round(average, 1).ToString("0.0", CultureInfo.InvariantCulture)} of 5.");

        var bySubCategory = await query
            .GroupBy(rating => rating.Request!.SubCategory!.Name)
            .Select(group => new { Name = group.Key, Count = group.Count(), Average = group.Average(rating => (double)rating.Score) })
            .OrderBy(group => group.Average).ThenByDescending(group => group.Count).ThenBy(group => group.Name)
            .Take(8)
            .ToListAsync(cancellationToken);
        lines.Add("By sub-category, lowest average first:");
        lines.AddRange(bySubCategory.Select(group => $"{group.Name}: {Math.Round(group.Average, 1).ToString("0.0", CultureInfo.InvariantCulture)} from {Plural(group.Count, "rating", "ratings")}"));

        var rows = await query.Include(rating => rating.Request).ThenInclude(request => request!.Assignee)
            .OrderBy(rating => rating.Score).ThenByDescending(rating => rating.RatedAt)
            .Take(15)
            .ToListAsync(cancellationToken);
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        lines.Add($"The lowest {Plural(rows.Count, "rating", "ratings")}:");
        foreach (var rating in rows.Where(rating => rating.Request is not null))
        {
            var request = rating.Request!;
            var token = context.Request(request, SlaCalculator.Evaluate(request, now, atRiskPercent), "resolved");
            lines.Add(
                $"{token} {rating.Score.ToString(CultureInfo.InvariantCulture)} of 5 on {AssistantService.Local(rating.RatedAt, context.Offset)}, assignee {(request.Assignee is null ? "none" : context.Person(request.Assignee.Id, request.Assignee.FullName))}"
                + (string.IsNullOrWhiteSpace(rating.Comment) ? string.Empty : $": {context.Session.Redact(rating.Comment, 250).Replace('\n', ' ')}"));
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> AuditAsync(AdminToolCall call, AdminAssistantContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var days = Number(call, "days", 1, 90) ?? 7;
        var since = now.AddDays(-days);
        var query = db.AuditEntries.AsNoTracking().Where(entry => entry.CreatedAt >= since);
        var filters = new List<string> { $"the last {days.ToString(CultureInfo.InvariantCulture)} days" };

        if (Arg(call, "action") is { } action)
        {
            var known = AuditActions.All.FirstOrDefault(item => string.Equals(item, action, StringComparison.OrdinalIgnoreCase)) ?? throw new LookException($"action must be one of {string.Join(", ", AuditActions.All)}.");
            query = query.Where(entry => entry.Action == known);
            filters.Add(known);
        }

        if (Arg(call, "who") is { } who)
        {
            var id = PersonId(context, who);
            query = query.Where(entry => entry.ActorId == id || entry.TargetUserId == id);
            filters.Add($"involving {who}");
        }

        var total = await query.CountAsync(cancellationToken);
        var lines = new List<string> { $"{Plural(total, "audit entry", "audit entries")} ({string.Join(", ", filters)})." };
        if (total == 0)
        {
            return lines;
        }

        var byAction = await query.GroupBy(entry => entry.Action).Select(group => new { Action = group.Key, Count = group.Count() }).OrderByDescending(row => row.Count).ToListAsync(cancellationToken);
        lines.Add("By action: " + string.Join(", ", byAction.Select(row => $"{AssistantService.WordBreak().Replace(row.Action, " ").ToLowerInvariant()} {row.Count.ToString(CultureInfo.InvariantCulture)}")) + ".");

        var limit = Number(call, "limit", 1, 30) ?? 15;
        var rows = await query.Include(entry => entry.Actor).Include(entry => entry.TargetUser)
            .OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        foreach (var entry in rows)
        {
            lines.Add(
                $"{AssistantService.Local(entry.CreatedAt, context.Offset)} {AssistantService.WordBreak().Replace(entry.Action, " ").ToLowerInvariant()} by {(entry.Actor is null ? "the system" : context.Person(entry.Actor.Id, entry.Actor.FullName))}"
                + (entry.TargetUser is null ? string.Empty : $" on {context.Person(entry.TargetUser.Id, entry.TargetUser.FullName)}")
                + (string.IsNullOrWhiteSpace(entry.Detail) ? string.Empty : $": {context.Session.Redact(entry.Detail, 200).Replace('\n', ' ')}"));
        }

        return lines;
    }

    private async Task<IReadOnlyList<string>> SettingsAsync(AdminToolCall call, CancellationToken cancellationToken)
    {
        IQueryable<AppSetting> query = db.AppSettings.AsNoTracking();
        if (Arg(call, "prefix") is { } prefix)
        {
            query = query.Where(setting => setting.Key.StartsWith(prefix));
        }

        var rows = await query.OrderBy(setting => setting.Key).ToListAsync(cancellationToken);
        var lines = new List<string> { $"{Plural(rows.Count, "setting", "settings")}. They are read when the API starts, and there is no screen for them." };
        lines.AddRange(rows.Select(setting => $"{setting.Key} = {setting.Value} ({setting.ValueType}): {setting.Description}"));
        return lines;
    }

    // ---------------------------------------------------------------- arguments

    private static string? Arg(AdminToolCall call, string name) =>
        call.Args.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static int? Number(AdminToolCall call, string name, int min, int max)
    {
        if (Arg(call, name) is not { } text)
        {
            return null;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new LookException($"{name} must be a whole number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}.");
        }

        return value;
    }

    private static int PersonId(AdminAssistantContext context, string token) =>
        context.TryPersonId(token, out var id) ? id : throw new LookException($"{token} is not a person you were given.");

    private static string Plural(int count, string one, string many) => $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";
}
