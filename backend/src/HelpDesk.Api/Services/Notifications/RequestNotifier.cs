using System.Globalization;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services.Notifications;

/// <summary>
/// The automation of Module 13: it decides who gets which email for what happened to a request. Every call comes
/// after the change was saved, never throws, and never waits for the mail server, so an email problem cannot undo
/// or fail the action. The calls do not take the caller's cancellation token: once the change is saved, the emails
/// go out even if the caller hung up (US-13.1 AC4, US-13.4). Emails carry the reference, title, status, a link and
/// the public comment of the change; internal notes, passwords and tokens never go in (US-13.2 AC6). Each email also
/// leaves a line in the recipient's notification bell, except for the person who did the action.
/// </summary>
public interface IRequestNotifier
{
    /// <summary>
    /// A request was created: the Requester's confirmation, then the assignment emails or, when nobody was available,
    /// the Admin alert. A request that needs approval sends the "sent for approval" email to the Requester and the
    /// approval email to the approver instead (US-9.1 AC4, US-13.3).
    /// </summary>
    Task RequestCreatedAsync(int requestId);

    /// <summary>The status changed. A resolution goes to the Requester as the "resolved" email with the resolution comment.</summary>
    Task StatusChangedAsync(int requestId, RequestStatus from, string? comment, int? actorId = null);

    Task ReopenedAsync(int requestId, string reason, int? actorId = null);

    /// <summary>An Admin assigned or reassigned the request: the new Assignee and the Requester are told.</summary>
    Task AssignedAsync(int requestId, int? actorId = null);

    /// <summary>An Assignee put the request on hold for approval: the Admin who decides is asked (US-9.7). The Requester already gets the status email.</summary>
    Task ApprovalRequestedAsync(int requestId, int? actorId = null);

    /// <summary>
    /// An approval was decided (US-13.3). The Requester is told the outcome with the reason. After an approval the new
    /// Assignee is told, or, when nobody was available, the Admins are alerted. After a decision on an Assignee's hold the
    /// Assignee is told.
    /// </summary>
    Task ApprovalDecidedAsync(int requestId, int approvalId, int? actorId = null);

    /// <summary>An approval waited 2 working days without a decision: the approver gets one reminder (US-9.6).</summary>
    Task ApprovalReminderAsync(int requestId, int approvalId);

    /// <summary>Support asked the Requester a question and has waited 2 working days for the answer: the Requester gets one reminder.</summary>
    Task ReplyReminderAsync(int requestId);

    /// <summary>A request is close to its deadline or past it: the Assignee who is responsible for it gets one warning of each kind.</summary>
    Task SlaWarningAsync(int requestId, int assigneeId, SlaWarningKind kind);

    /// <summary>An Assignee asked for their request to be given to someone else: every Admin is told, with the reason.</summary>
    Task ReassignAskedAsync(int requestId, int askId, int? actorId = null);

    /// <summary>An Admin left the request where it was: the Assignee who asked gets the answer.</summary>
    Task ReassignDeclinedAsync(int requestId, int askId, string reason, int? actorId = null);

    /// <summary>
    /// An Admin gave the request to someone else because its Assignee asked. In-app only. The new Assignee and the Requester are told
    /// by <see cref="AssignedAsync"/>.
    /// </summary>
    Task ReassignAcceptedAsync(int requestId, int askId, int? actorId = null);

    /// <summary>
    /// A comment or internal note was saved. In-app only, no email: a public comment tells the other side of the
    /// conversation, an internal note tells the Assignee and nobody the Requester can see.
    /// </summary>
    Task CommentAddedAsync(int requestId, int commentId);

    /// <summary>The Requester rated the resolution. In-app only: the Assignee who did the work sees the score and the comment.</summary>
    Task RatedAsync(int requestId, int? actorId = null);
}

public sealed class RequestNotifier(
    AppDbContext db,
    IEmailOutbox outbox,
    IOptions<NotificationOptions> options,
    TimeProvider clock,
    ILogger<RequestNotifier> logger) : IRequestNotifier
{
    /// <summary>The person who did the action of the call being prepared. They are not told about their own action.</summary>
    private int? actor;

    private readonly List<Notification> bell = [];

    public Task RequestCreatedAsync(int requestId) =>
        RunAsync("Created", requestId, async request =>
        {
            if (request is { Status: RequestStatus.BlockedWaitingForApproval, HoldReason: HoldReason.Approval })
            {
                await SendApprovalRequestedAsync(request);
                return;
            }

            Send("Created", request, request.Requester, new EmailContent(
                $"[{request.Reference}] We received your request",
                "We received your request",
                "Thank you. Your request is logged and support will pick it up.",
                Facts(request),
                "View request",
                Link(request)));

            if (request.Assignee is not null)
            {
                SendAssigned(request);
            }
            else if (!request.SubCategory!.RequiresApproval)
            {
                await NotifyAdminsAsync(request);
            }
        }, byRequester: true);

    public Task StatusChangedAsync(int requestId, RequestStatus from, string? comment, int? actorId = null) =>
        RunAsync("StatusChanged", requestId, request =>
        {
            var oldLabel = StatusTransitions.Label(from);
            var newLabel = Status(request);
            var resolved = request.Status == RequestStatus.Resolved;
            var quote = string.IsNullOrWhiteSpace(comment)
                ? ((string Label, string Text)?)null
                : (resolved ? "Resolution" : "Message from support", comment.Trim());

            var facts = Facts(request, ("Previous status", oldLabel));
            if (resolved)
            {
                Send("Resolved", request, request.Requester, new EmailContent(
                    $"[{request.Reference}] Your request was resolved",
                    "Your request was resolved",
                    "Support marked your request as resolved. If it is not fixed, you can reopen it from the request page.",
                    facts,
                    "View request",
                    Link(request),
                    quote));
            }
            else if (request is { Status: RequestStatus.BlockedWaitingForApproval, HoldReason: HoldReason.Information })
            {
                // Support asked a question and waits for the answer: the Requester is told so plainly, not with a routine status change.
                Send("ReplyNeeded", request, request.Requester, ReplyNeededContent(request, facts, quote));
            }
            else
            {
                Send("StatusChanged", request, request.Requester, StatusChangedContent(request, oldLabel, newLabel, facts, quote));
            }

            Send("StatusChanged", request, request.Assignee, StatusChangedContent(request, oldLabel, newLabel, facts, quote));
            return Task.CompletedTask;
        }, actorId);

    public Task AssignedAsync(int requestId, int? actorId = null) =>
        RunAsync("Assigned", requestId, request =>
        {
            if (request.Assignee is not null)
            {
                SendAssigned(request);
            }

            return Task.CompletedTask;
        }, actorId);

    public Task ReassignAskedAsync(int requestId, int askId, int? actorId = null) =>
        RunAsync("ReassignAsked", requestId, async request =>
        {
            var ask = await AskAsync(askId);
            if (ask is null)
            {
                return;
            }

            var content = new EmailContent(
                $"[{request.Reference}] {ask.AskedBy!.FullName} asks to reassign this request",
                "An Assignee asks to reassign a request",
                $"{ask.AskedBy.FullName} asks for this {request.Priority} priority request to be given to someone else. It stays with them until an Admin decides.",
                Facts(request, ("Priority", request.Priority.ToString()), ("Requester", request.Requester!.FullName)),
                "Open request",
                Link(request),
                ("Reason", ask.Reason));

            foreach (var admin in await ActiveAdminsAsync())
            {
                Send("ReassignAsked", request, admin, content);
            }
        }, actorId);

    public Task ReassignDeclinedAsync(int requestId, int askId, string reason, int? actorId = null) =>
        RunAsync("ReassignDeclined", requestId, async request =>
        {
            var ask = await AskAsync(askId);
            Send("ReassignDeclined", request, ask?.AskedBy, new EmailContent(
                $"[{request.Reference}] The request stays with you",
                "The request stays with you",
                "You asked for this request to be given to someone else. An Admin decided to leave it with you.",
                Facts(request),
                "Open request",
                Link(request),
                ("Answer from the Admin", reason.Trim())));
        }, actorId);

    public Task ReassignAcceptedAsync(int requestId, int askId, int? actorId = null) =>
        RunAsync("ReassignAccepted", requestId, async request =>
        {
            var ask = await AskAsync(askId);

            // No link: the request is no longer theirs to open.
            Record("ReassignAccepted", request, ask?.AskedBy, "The request was reassigned", $"As you asked, {request.Assignee!.FullName} handles this request now.", linked: false);
        }, actorId);

    private Task<ReassignAsk?> AskAsync(int askId) =>
        db.ReassignAsks.AsNoTracking().Include(ask => ask.AskedBy).FirstOrDefaultAsync(ask => ask.Id == askId);

    public Task ReopenedAsync(int requestId, string reason, int? actorId = null) =>
        RunAsync("Reopened", requestId, request =>
        {
            var content = new EmailContent(
                $"[{request.Reference}] The request was reopened",
                "The request was reopened",
                "The request was not resolved for the requester, so work starts again and the SLA clock is running.",
                Facts(request),
                "View request",
                Link(request),
                ("Reason", reason.Trim()));

            Send("Reopened", request, request.Requester, content);
            Send("Reopened", request, request.Assignee, content);
            return Task.CompletedTask;
        }, actorId);

    private EmailContent ReplyNeededContent(Request request, IReadOnlyList<(string, string)> facts, (string, string)? quote) =>
        new(
            $"[{request.Reference}] Support needs your reply",
            "Support is waiting for your reply",
            "Support asked you a question and cannot continue until you answer. Open the request and write your reply, and the work carries on.",
            facts,
            "Reply on the request",
            Link(request),
            quote);

    private EmailContent StatusChangedContent(
        Request request,
        string oldLabel,
        string newLabel,
        IReadOnlyList<(string, string)> facts,
        (string, string)? quote) =>
        new(
            $"[{request.Reference}] Status changed to {newLabel}",
            "The status of a request changed",
            $"The status changed from {oldLabel} to {newLabel}.",
            facts,
            "View request",
            Link(request),
            quote);

    public Task ApprovalRequestedAsync(int requestId, int? actorId = null) =>
        RunAsync("ApprovalRequested", requestId, request => SendApprovalRequestedAsync(request, includeRequester: false), actorId);

    public Task ApprovalReminderAsync(int requestId, int approvalId) =>
        RunAsync("ApprovalReminder", requestId, async request =>
        {
            var approval = await db.RequestApprovals
                .AsNoTracking()
                .Include(item => item.Approver)
                .FirstOrDefaultAsync(item => item.Id == approvalId && item.Decision == ApprovalDecision.Pending);
            if (approval is null)
            {
                return;
            }

            var waiting = approval.RequestedAt.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            var content = new EmailContent(
                $"[{request.Reference}] Reminder: approval needed for {request.Requester!.FullName}",
                "A request is still waiting for your decision",
                $"{request.Requester.FullName}'s {request.SubCategory!.Name} request has waited for a decision since {waiting}. Nothing starts until it is approved or rejected.",
                Facts(request, ApproverFacts(request, approval).ToArray()),
                "Review request",
                Link(request),
                ReasonQuote(request, approval));

            foreach (var approver in await ApproversAsync(approval, request))
            {
                Send("ApprovalReminder", request, approver, content);
            }
        });

    public Task ReplyReminderAsync(int requestId) =>
        RunAsync("ReplyReminder", requestId, async request =>
        {
            // The hold may have ended while the reminder was being prepared: then there is nothing to remind about.
            if (request is not { Status: RequestStatus.BlockedWaitingForApproval, HoldReason: HoldReason.Information })
            {
                return;
            }

            var question = await db.RequestComments
                .AsNoTracking()
                .Where(comment => comment.RequestId == request.Id && !comment.IsInternal && comment.AuthorId != request.RequesterId)
                .OrderByDescending(comment => comment.CreatedAt)
                .ThenByDescending(comment => comment.Id)
                .FirstOrDefaultAsync();

            Send("ReplyReminder", request, request.Requester, new EmailContent(
                $"[{request.Reference}] Reminder: support is waiting for your reply",
                "Support is still waiting for your reply",
                "Support asked you a question and cannot continue until you answer. Open the request and write your reply, and the work carries on.",
                Facts(request),
                "Reply on the request",
                Link(request),
                question is null ? ((string Label, string Text)?)null : ("Message from support", question.Body.Trim())));
        });

    public Task SlaWarningAsync(int requestId, int assigneeId, SlaWarningKind kind) =>
        RunAsync("SlaWarning", requestId, request =>
        {
            // Resolved, put on hold or handed over while the warning was being prepared: then there is nothing to warn this person about.
            if (request.SlaDueAt is null || request.AssigneeId != assigneeId)
            {
                return Task.CompletedTask;
            }

            // From the time used, not from the due time: a request that was late before a pause or a priority change restarts with "due now".
            var remaining = SlaCalculator.Evaluate(request, clock.GetUtcNow(), atRiskPercent: 100).RemainingMinutes;
            var time = AssistantAttention.Duration(Math.Abs(remaining));
            var target = AssistantAttention.Duration(request.SlaTargetMinutes);
            var about = $"{request.Requester!.FullName}'s {request.Priority} priority request";
            const string Hold = "If you are waiting for someone else, put it on hold and the clock stops.";

            var content = kind == SlaWarningKind.Overdue
                ? new EmailContent(
                    $"[{request.Reference}] Overdue: this request is past its deadline",
                    "A request is overdue",
                    $"{about} passed its {target} target {time} ago. {Hold}",
                    Facts(request, ("Priority", request.Priority.ToString()), ("Overdue by", time)),
                    "Open request",
                    Link(request))
                : new EmailContent(
                    $"[{request.Reference}] At risk: {time} left on this request",
                    "A request is close to its deadline",
                    $"{about} has {time} left of its {target} target. {Hold}",
                    Facts(request, ("Priority", request.Priority.ToString()), ("Time left", time)),
                    "Open request",
                    Link(request));

            Send(kind == SlaWarningKind.Overdue ? "SlaOverdue" : "SlaAtRisk", request, request.Assignee, content);
            return Task.CompletedTask;
        });

    public Task ApprovalDecidedAsync(int requestId, int approvalId, int? actorId = null) =>
        RunAsync("ApprovalDecided", requestId, async request =>
        {
            var approval = await db.RequestApprovals
                .AsNoTracking()
                .Include(item => item.DecidedBy)
                .FirstOrDefaultAsync(item => item.Id == approvalId);
            if (approval is null)
            {
                return;
            }

            var by = approval.DecidedBy?.FullName ?? "the approver";
            var reason = string.IsNullOrWhiteSpace(approval.DecisionReason) ? ((string, string)?)null : ("Reason", approval.DecisionReason.Trim());

            if (approval.Decision == ApprovalDecision.Rejected)
            {
                var content = new EmailContent(
                    $"[{request.Reference}] Your request was rejected",
                    "Your request was rejected",
                    $"{by} rejected this request, so it is closed. A rejected request cannot be reopened. If you still need it, raise a new request.",
                    Facts(request, ("Decided by", by)),
                    "View request",
                    Link(request),
                    reason);
                Send("Rejected", request, request.Requester, content);
                if (approval.Kind == ApprovalKind.AssigneeHold)
                {
                    Send("Rejected", request, request.Assignee, content);
                }

                return;
            }

            var assignedLine = request.Assignee is null
                ? "It is waiting for an Assignee, and the Admins were told."
                : $"{request.Assignee.FullName} will handle it.";
            Send("Approved", request, request.Requester, new EmailContent(
                $"[{request.Reference}] Your request was approved",
                "Your request was approved",
                $"{by} approved this request. {assignedLine}",
                Facts(request, ("Decided by", by)),
                "View request",
                Link(request),
                reason));

            if (approval.Kind == ApprovalKind.AssigneeHold)
            {
                Send("Approved", request, request.Assignee, new EmailContent(
                    $"[{request.Reference}] The approval you asked for was granted",
                    "The approval was granted",
                    $"{by} approved the request, so it is back in progress and the SLA clock is running again.",
                    Facts(request, ("Decided by", by)),
                    "Open request",
                    Link(request),
                    reason));
            }
            else if (request.Assignee is not null)
            {
                SendAssignedToAssignee(request);
            }
            else
            {
                await NotifyAdminsAsync(request);
            }
        }, actorId);

    public Task CommentAddedAsync(int requestId, int commentId) =>
        RunAsync("CommentAdded", requestId, async request =>
        {
            var comment = await db.RequestComments
                .AsNoTracking()
                .Include(item => item.Author)
                .FirstOrDefaultAsync(item => item.Id == commentId && item.RequestId == requestId);
            if (comment is null)
            {
                return;
            }

            actor = comment.AuthorId;
            var author = comment.Author?.FullName ?? "Someone";
            var byRequester = comment.AuthorId == request.RequesterId;
            var title = comment.IsInternal ? $"{author} added an internal note" : byRequester ? $"{author} replied" : $"{author} commented";

            // An internal note never reaches the Requester. A reply from the Requester goes to the Assignee, support's goes to the Requester.
            var recipients = new List<ApplicationUser?> { request.Assignee };
            if (!comment.IsInternal && !byRequester)
            {
                recipients.Add(request.Requester);
            }

            foreach (var recipient in recipients.Where(item => item is not null).DistinctBy(item => item!.Id))
            {
                Record("CommentAdded", request, recipient, title, Clip(comment.Body, 200));
            }
        });

    public Task RatedAsync(int requestId, int? actorId = null) =>
        RunAsync("Rated", requestId, async request =>
        {
            var rating = await db.RequestRatings.AsNoTracking().FirstOrDefaultAsync(item => item.RequestId == requestId);
            if (rating is null || request.Assignee is null)
            {
                return;
            }

            var stars = new string('★', rating.Score) + new string('☆', 5 - rating.Score);
            Record("Rated", request, request.Assignee, $"{request.Requester!.FullName} rated the resolution {rating.Score} of 5", string.IsNullOrWhiteSpace(rating.Comment) ? stars : Clip(rating.Comment, 200));
        }, actorId);

    private async Task SendApprovalRequestedAsync(Request request, bool includeRequester = true)
    {
        var approval = await db.RequestApprovals
            .AsNoTracking()
            .Include(item => item.Approver)
            .Include(item => item.RequestedBy)
            .Where(item => item.RequestId == request.Id && item.Decision == ApprovalDecision.Pending)
            .FirstOrDefaultAsync();
        if (approval is null)
        {
            return;
        }

        var approverName = approval.ApproverType == ApproverType.ReportingManager ? approval.Approver!.FullName : "an Admin";
        if (includeRequester)
        {
            Send("SentForApproval", request, request.Requester, new EmailContent(
                $"[{request.Reference}] Your request was sent for approval",
                "Your request was sent for approval",
                $"Your {request.SubCategory!.Name} request needs approval before any work starts. It was sent to {approverName}, and you will get an email with the decision.",
                Facts(request, ApprovalFacts(request).ToArray()),
                "View request",
                Link(request)));
        }

        var asked = approval.Kind == ApprovalKind.AssigneeHold
            ? $"{approval.RequestedBy?.FullName ?? request.Assignee?.FullName ?? "The Assignee"} put this {request.SubCategory!.Name} request on hold and asks for approval to continue. The SLA clock is paused until you decide."
            : $"{request.Requester!.FullName} asked for {request.SubCategory!.Name}. Nothing starts until it is approved. Sign in to read the details and approve or reject it.";
        var content = new EmailContent(
            $"[{request.Reference}] Approval needed: {request.SubCategory.Name} for {request.Requester!.FullName}",
            "A request is waiting for your decision",
            asked,
            Facts(request, ApproverFacts(request, approval).ToArray()),
            "Review request",
            Link(request),
            ReasonQuote(request, approval));

        foreach (var approver in await ApproversAsync(approval, request))
        {
            Send("ApprovalRequested", request, approver, content);
        }
    }

    /// <summary>The approver, or every Admin when the request has no reporting manager and any Admin may decide.</summary>
    private async Task<List<ApplicationUser>> ApproversAsync(RequestApproval approval, Request request)
    {
        if (approval.ApproverType == ApproverType.ReportingManager)
        {
            return [approval.Approver!];
        }

        return await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && user.Id != request.RequesterId
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Admin)))
            .ToListAsync();
    }

    private static List<(string Label, string Value)> ApproverFacts(Request request, RequestApproval approval)
    {
        var facts = new List<(string, string)> { ("Requested by", request.Requester!.FullName) };
        facts.AddRange(ApprovalFacts(request));
        if (!string.IsNullOrWhiteSpace(approval.AiSummary))
        {
            facts.Add(("Summary (AI-generated)", approval.AiSummary.Trim()));
        }

        return facts;
    }

    private static List<(string Label, string Value)> ApprovalFacts(Request request)
    {
        var facts = new List<(string, string)>();
        if (request.VpnStartDate is { } start && request.VpnDurationMonths is { } months)
        {
            facts.Add(("Start date", start.ToString("d MMM yyyy", CultureInfo.InvariantCulture)));
            facts.Add(("Duration", months == 1 ? "1 month" : $"{months} months"));
            facts.Add(("Access ends", start.AddMonths(months).AddDays(-1).ToString("d MMM yyyy", CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrWhiteSpace(request.TargetSystem))
        {
            facts.Add(("System", request.TargetSystem));
        }

        return facts;
    }

    /// <summary>What the Requester wrote: the VPN reason, or else the description. It never replaces what they wrote.</summary>
    /// <summary>
    /// What the approver should read first. When an Assignee put the request on hold and wrote why, that is the reason to decide on;
    /// otherwise it is what the Requester asked for.
    /// </summary>
    private static (string Label, string Text)? ReasonQuote(Request request, RequestApproval approval) =>
        approval is { Kind: ApprovalKind.AssigneeHold, RequestNote.Length: > 0 }
            ? ("Why approval is needed", approval.RequestNote)
            : ("Reason", !string.IsNullOrWhiteSpace(request.VpnReason) ? request.VpnReason : request.Description);

    private void SendAssigned(Request request)
    {
        SendAssignedToAssignee(request);
        var assignee = request.Assignee!;

        Send("Assigned", request, request.Requester, new EmailContent(
            $"[{request.Reference}] Your request was assigned",
            "Your request was assigned",
            $"{assignee.FullName} will handle your request.",
            Facts(request, ("Assigned to", assignee.FullName)),
            "View request",
            Link(request)));
    }

    private void SendAssignedToAssignee(Request request) =>
        Send("Assigned", request, request.Assignee, new EmailContent(
            $"[{request.Reference}] A request was assigned to you",
            "A request was assigned to you",
            $"{request.Requester!.FullName} raised a {request.Priority} priority request in {request.SubCategory!.Name}.",
            Facts(request),
            "Open request",
            Link(request)));

    private async Task NotifyAdminsAsync(Request request)
    {
        var content = new EmailContent(
            $"[{request.Reference}] No Assignee is available",
            "No Assignee is available",
            $"Nobody could take this {request.SubCategory!.Name} request, so it stays New and unassigned. Please assign it.",
            Facts(request),
            "Open request",
            Link(request));

        foreach (var admin in await ActiveAdminsAsync())
        {
            Send("NoAssignee", request, admin, content);
        }
    }

    private Task<List<ApplicationUser>> ActiveAdminsAsync() =>
        db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Admin)))
            .ToListAsync();

    private async Task RunAsync(string name, int requestId, Func<Request, Task> compose, int? actorId = null, bool byRequester = false)
    {
        try
        {
            var request = await db.Requests
                .AsNoTracking()
                .Include(item => item.Requester)
                .Include(item => item.Assignee)
                .Include(item => item.SubCategory)
                .FirstOrDefaultAsync(item => item.Id == requestId);

            if (request is not null)
            {
                actor = byRequester ? request.RequesterId : actorId;
                await compose(request);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Emails for {Event} on request {RequestId} could not be prepared", name, requestId);
        }
        finally
        {
            await SaveBellAsync(name, requestId);
            actor = null;
        }
    }

    /// <summary>Saves the bell lines the call queued. A failure is logged and never reaches the caller.</summary>
    private async Task SaveBellAsync(string name, int requestId)
    {
        if (bell.Count == 0)
        {
            return;
        }

        var lines = bell.ToList();
        bell.Clear();
        try
        {
            db.Notifications.AddRange(lines);
            await db.SaveChangesAsync();
        }
        catch (Exception exception)
        {
            foreach (var line in lines)
            {
                db.Entry(line).State = EntityState.Detached;
            }

            logger.LogError(exception, "Notifications for {Event} on request {RequestId} could not be saved", name, requestId);
        }
    }

    /// <summary>Leaves one line in a person's bell. The person who did the action, and anyone who cannot sign in, get none.</summary>
    private void Record(string name, Request request, ApplicationUser? recipient, string title, string? body, bool linked = true)
    {
        if (recipient is null || !recipient.IsActive || recipient.Id == actor)
        {
            return;
        }

        bell.Add(new Notification
        {
            UserId = recipient.Id,
            Type = name,
            Title = Clip(title, 150)!,
            Body = Clip(body, 300),
            RequestId = linked ? request.Id : null,
            Reference = request.Reference,
            RequestTitle = Clip(request.Title, 200),
            CreatedAt = clock.GetUtcNow(),
        });
    }

    private static string? Clip(string? text, int max)
    {
        var clean = text?.Trim();
        return clean is { Length: > 0 } && clean.Length > max ? clean[..(max - 1)].TrimEnd() + "…" : clean;
    }

    /// <summary>Queues one email. A missing or inactive recipient is skipped; one bad recipient never stops the rest.</summary>
    private void Send(string name, Request request, ApplicationUser? recipient, EmailContent content)
    {
        if (recipient is null || !recipient.IsActive)
        {
            return;
        }

        Record(name, request, recipient, content.Heading, content.Intro);

        if (string.IsNullOrWhiteSpace(recipient.Email))
        {
            return;
        }

        try
        {
            outbox.Enqueue(new OutboundEmail(EmailTemplate.Render(recipient.Email, content), name, request.Reference, recipient.Id));
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Email {Event} for {Reference} to user {RecipientId} could not be prepared", name, request.Reference, recipient.Id);
        }
    }

    private static string Status(Request request) => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason is { } reason and not HoldReason.Approval
        ? $"{StatusTransitions.Label(request.Status, reason)} ({HoldText(reason)})"
        : StatusTransitions.Label(request.Status, request.HoldReason);

    private static string HoldText(HoldReason reason) => reason switch
    {
        HoldReason.Information => "Information",
        HoldReason.ThirdParty => "Third party",
        _ => "Approval",
    };

    private static List<(string Label, string Value)> Facts(Request request, params (string Label, string Value)[] extra)
    {
        var facts = new List<(string, string)>
        {
            ("Reference", request.Reference),
            ("Title", request.Title),
            ("Status", Status(request)),
        };
        facts.AddRange(extra);
        return facts;
    }

    private string Link(Request request) => $"{options.Value.PublicBaseUrl.TrimEnd('/')}/requests/{request.Id}";
}
