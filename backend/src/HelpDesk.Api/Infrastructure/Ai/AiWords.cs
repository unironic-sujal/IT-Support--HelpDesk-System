using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The words a model reads for things the database keeps as codes: what a message went with, and what happened to a request. They match
/// the words on screen (the conversation and the request history), so an answer speaks the same language as the page beside it.
/// </summary>
public static class AiWords
{
    private const int ValueLength = 60;
    private const int ReasonLength = 150;

    /// <summary>What a message was written with, such as "how it was resolved". Null for a plain reply and for an internal note.</summary>
    public static string? About(CommentKind kind, HoldReason? holdReason) => kind switch
    {
        CommentKind.OnHold => holdReason switch
        {
            HoldReason.Information => "asked for information when putting it on hold",
            HoldReason.ThirdParty => "put it on hold for a third party",
            HoldReason.Approval => "put it on hold to ask for approval",
            _ => "put it on hold",
        },
        CommentKind.Resolution => "how it was resolved",
        CommentKind.Rejection => "why the approval was rejected",
        CommentKind.Approval => "note with the approval",
        CommentKind.Reopening => "why it was reopened",
        _ => null,
    };

    /// <summary>One event of a request's history in words, with its reason. Every value a person could have written goes through <paramref name="redact"/>.</summary>
    public static string Event(RequestHistory entry, Func<string?, int, string> redact)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(redact);

        var from = redact(entry.OldValue, ValueLength);
        var to = redact(entry.NewValue, ValueLength);
        var words = entry.EventType switch
        {
            HistoryEventType.Created => "request created",
            HistoryEventType.StatusChanged => StatusEvent(entry),
            HistoryEventType.PriorityChanged => $"priority changed from {from} to {to}",
            HistoryEventType.Assigned => to.Length == 0 ? "assignee removed" : from.Length == 0 ? $"assigned to {to}" : $"reassigned from {from} to {to}",
            HistoryEventType.ApprovalRequested => to.Length == 0 ? "approval requested" : $"approval requested from {to}",
            HistoryEventType.Approved => "approved",
            HistoryEventType.Rejected => "rejected",
            HistoryEventType.Reopened => "reopened",
            HistoryEventType.ReminderSent => "reminder sent",
            HistoryEventType.VpnExpirySet => $"VPN access ends {to}",
            HistoryEventType.Rated => from.Length == 0 ? $"rated {to} of 5" : $"rating changed from {from} to {to} of 5",
            HistoryEventType.AttachmentAdded => $"file added: {to}",
            HistoryEventType.AttachmentRemoved => $"file removed: {from}",
            HistoryEventType.ReassignAsked => "the Assignee asked for it to go to someone else",
            HistoryEventType.ReassignDeclined => "an Admin left it with the Assignee",
            HistoryEventType.ReassignWithdrawn => "the Assignee no longer asks to hand it over",
            _ => entry.EventType.ToString(),
        };

        // The reason of a change of status is a code for a hold, which the words above already say.
        var reason = entry.EventType == HistoryEventType.StatusChanged && Enum.TryParse<HoldReason>(entry.Reason, out _) ? string.Empty : redact(entry.Reason, ReasonLength).Replace('\n', ' ');
        return reason.Length == 0 ? words : $"{words} ({reason})";
    }

    private static string StatusEvent(RequestHistory entry)
    {
        var wasHeld = entry.OldValue == nameof(RequestStatus.BlockedWaitingForApproval);
        return entry.NewValue switch
        {
            nameof(RequestStatus.BlockedWaitingForApproval) => entry.Reason switch
            {
                nameof(HoldReason.Information) => "put on hold, waiting for information from the requester",
                nameof(HoldReason.ThirdParty) => "put on hold, waiting for a third party",
                nameof(HoldReason.Approval) => "put on hold, waiting for approval",
                _ => "put on hold",
            },
            nameof(RequestStatus.InProgress) => wasHeld ? "work resumed" : "work started",
            nameof(RequestStatus.Resolved) => "resolved",
            nameof(RequestStatus.New) => wasHeld ? "back in the queue as New" : "received as New",
            _ => "status changed",
        };
    }
}
