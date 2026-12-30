using System.Globalization;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>What decides how soon an Assignee has to look at a request.</summary>
public sealed record AttentionInput(
    RequestStatus Status,
    HoldReason? HoldReason,
    SlaState Sla,
    int? MinutesToDue,
    Priority Priority,
    bool IsOutage,
    bool WaitingForMyReply,
    int HoursWaitingForMyReply,
    int Reopened,
    int HoursSinceAssigned,
    bool ReassignAsked = false);

/// <summary>
/// The order of "what needs my attention first". It is worked out by fixed rules, so the answer is the same every time and can be
/// explained: the model words the top of this list and never decides the order. A request on hold for an approval is waiting for
/// somebody else, so it goes to the end unless the requester has written since. One on hold for information is the Assignee's turn again as
/// soon as the requester has answered. Asking for a request to be reassigned does not move it: until an Admin decides it is still theirs.
/// </summary>
public static class AssistantAttention
{
    public static (int Score, IReadOnlyList<string> Reasons) Score(AttentionInput input)
    {
        var score = 0;
        var reasons = new List<string>();

        switch (input.Sla)
        {
            case SlaState.Overdue:
                score += 100 + Math.Min(Math.Abs(input.MinutesToDue ?? 0) / 60, 48);
                reasons.Add(input.MinutesToDue is int late && late < 0 ? $"Overdue by {Duration(-late)}" : "Overdue");
                break;
            case SlaState.AtRisk:
                score += 70;
                reasons.Add(input.MinutesToDue is int left && left > 0 ? $"At risk of missing its target, due in {Duration(left)}" : "At risk of missing its target");
                break;
        }

        var priorityPoints = input.Priority switch
        {
            Priority.Critical => 40,
            Priority.High => 25,
            Priority.Medium => 10,
            _ => 0,
        };
        score += priorityPoints;
        if (input.Priority is Priority.Critical or Priority.High)
        {
            reasons.Add($"{input.Priority} priority");
        }

        if (input.IsOutage)
        {
            score += 30;
            reasons.Add("Part of an outage");
        }

        if (input.WaitingForMyReply)
        {
            score += 20 + Math.Min(input.HoursWaitingForMyReply, 24) / 2;
            var waited = input.HoursWaitingForMyReply >= 1 ? Duration(input.HoursWaitingForMyReply * 60) : null;
            reasons.Add(input.Status == RequestStatus.BlockedWaitingForApproval && input.HoldReason == HoldReason.Information
                ? $"The requester answered your question{(waited is null ? string.Empty : $" {waited} ago")}, so work can resume"
                : $"The requester wrote last{(waited is null ? string.Empty : $" and has been waiting {waited}")}");
        }

        if (input.Status == RequestStatus.New)
        {
            score += 15 + Math.Min(input.HoursSinceAssigned, 24) / 2;
            reasons.Add("Not started yet");
        }

        if (input.Reopened > 0)
        {
            score += 15;
            reasons.Add(input.Reopened == 1 ? "Reopened once" : $"Reopened {input.Reopened.ToString(CultureInfo.InvariantCulture)} times");
        }

        if (input.Status == RequestStatus.BlockedWaitingForApproval && !input.WaitingForMyReply)
        {
            score -= 60;
            reasons.Add(input.HoldReason switch
            {
                HoldReason.Approval => "Waiting for an approval, nothing to do yet",
                HoldReason.Information => "Waiting for the requester to answer, nothing to do yet",
                _ => "Waiting for a third party",
            });
        }

        if (input.ReassignAsked)
        {
            reasons.Add("You asked for it to be reassigned; it is yours until an Admin decides");
        }

        return (score, reasons);
    }

    /// <summary>A length of time in words: "3h 20m", "2d 4h", "45m". Under a minute counts as "1m".</summary>
    public static string Duration(int minutes)
    {
        var total = Math.Max(minutes, 1);
        var days = total / (24 * 60);
        var hours = total % (24 * 60) / 60;
        var rest = total % 60;
        return days > 0
            ? hours > 0 ? $"{days.ToString(CultureInfo.InvariantCulture)}d {hours.ToString(CultureInfo.InvariantCulture)}h" : $"{days.ToString(CultureInfo.InvariantCulture)}d"
            : hours > 0
                ? rest > 0 ? $"{hours.ToString(CultureInfo.InvariantCulture)}h {rest.ToString(CultureInfo.InvariantCulture)}m" : $"{hours.ToString(CultureInfo.InvariantCulture)}h"
                : $"{rest.ToString(CultureInfo.InvariantCulture)}m";
    }
}
