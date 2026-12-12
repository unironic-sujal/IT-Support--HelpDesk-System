using System.Globalization;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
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
/// the public comment of the change; internal notes, passwords and tokens never go in (US-13.2 AC6).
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
    Task StatusChangedAsync(int requestId, RequestStatus from, string? comment);

    Task ReopenedAsync(int requestId, string reason);

    /// <summary>An Admin assigned or reassigned the request: the new Assignee and the Requester are told.</summary>
    Task AssignedAsync(int requestId);
}

public sealed class RequestNotifier(
    AppDbContext db,
    IEmailOutbox outbox,
    IOptions<NotificationOptions> options,
    ILogger<RequestNotifier> logger) : IRequestNotifier
{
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
        });

    public Task StatusChangedAsync(int requestId, RequestStatus from, string? comment) =>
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
            else
            {
                Send("StatusChanged", request, request.Requester, StatusChangedContent(request, oldLabel, newLabel, facts, quote));
            }

            Send("StatusChanged", request, request.Assignee, StatusChangedContent(request, oldLabel, newLabel, facts, quote));
            return Task.CompletedTask;
        });

    public Task AssignedAsync(int requestId) =>
        RunAsync("Assigned", requestId, request =>
        {
            if (request.Assignee is not null)
            {
                SendAssigned(request);
            }

            return Task.CompletedTask;
        });

    public Task ReopenedAsync(int requestId, string reason) =>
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
        });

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

    private async Task SendApprovalRequestedAsync(Request request)
    {
        var approval = await db.RequestApprovals
            .AsNoTracking()
            .Include(item => item.Approver)
            .Where(item => item.RequestId == request.Id && item.Decision == ApprovalDecision.Pending)
            .FirstOrDefaultAsync();
        if (approval is null)
        {
            return;
        }

        var approverName = approval.ApproverType == ApproverType.ReportingManager ? approval.Approver!.FullName : "an Admin";
        Send("SentForApproval", request, request.Requester, new EmailContent(
            $"[{request.Reference}] Your request was sent for approval",
            "Your request was sent for approval",
            $"Your {request.SubCategory!.Name} request needs approval before any work starts. It was sent to {approverName}, and you will get an email with the decision.",
            Facts(request, ApprovalFacts(request).ToArray()),
            "View request",
            Link(request)));

        var content = new EmailContent(
            $"[{request.Reference}] Approval needed: {request.SubCategory.Name} for {request.Requester!.FullName}",
            "A request is waiting for your decision",
            $"{request.Requester.FullName} asked for {request.SubCategory.Name}. Nothing starts until it is approved. Sign in to read the details and approve or reject it.",
            Facts(request, ApproverFacts(request, approval).ToArray()),
            "Review request",
            Link(request),
            ReasonQuote(request));

        foreach (var approver in await ApproversAsync(approval, request))
        {
            Send("ApprovalRequested", request, approver, content);
        }
    }

    /// <summary>The approver, or every Admin when the request has no reporting manager and any Admin may decide.</summary>
    private async Task<List<ApplicationUser>> ApproversAsync(RequestApproval approval, Request request)
    {
        if (approval.ApproverType != ApproverType.AdminFallback)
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
    private static (string Label, string Text)? ReasonQuote(Request request) =>
        ("Reason", !string.IsNullOrWhiteSpace(request.VpnReason) ? request.VpnReason : request.Description);

    private void SendAssigned(Request request)
    {
        var assignee = request.Assignee!;
        Send("Assigned", request, assignee, new EmailContent(
            $"[{request.Reference}] A request was assigned to you",
            "A request was assigned to you",
            $"{request.Requester!.FullName} raised a {request.Priority} priority request in {request.SubCategory!.Name}.",
            Facts(request),
            "Open request",
            Link(request)));

        Send("Assigned", request, request.Requester, new EmailContent(
            $"[{request.Reference}] Your request was assigned",
            "Your request was assigned",
            $"{assignee.FullName} will handle your request.",
            Facts(request, ("Assigned to", assignee.FullName)),
            "View request",
            Link(request)));
    }

    private async Task NotifyAdminsAsync(Request request)
    {
        var admins = await db.Users
            .AsNoTracking()
            .Where(user => user.IsActive
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Admin)))
            .ToListAsync();

        var content = new EmailContent(
            $"[{request.Reference}] No Assignee is available",
            "No Assignee is available",
            $"Nobody could take this {request.SubCategory!.Name} request, so it stays New and unassigned. Please assign it.",
            Facts(request),
            "Open request",
            Link(request));

        foreach (var admin in admins)
        {
            Send("NoAssignee", request, admin, content);
        }
    }

    private async Task RunAsync(string name, int requestId, Func<Request, Task> compose)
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
                await compose(request);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Emails for {Event} on request {RequestId} could not be prepared", name, requestId);
        }
    }

    /// <summary>Queues one email. A missing or inactive recipient is skipped; one bad recipient never stops the rest.</summary>
    private void Send(string name, Request request, ApplicationUser? recipient, EmailContent content)
    {
        if (recipient is null || !recipient.IsActive || string.IsNullOrWhiteSpace(recipient.Email))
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
