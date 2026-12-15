using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>What the order of a Requester's open requests rests on.</summary>
public sealed record RequesterAttentionInput(
    bool NeedsMe,
    int HoursWaitingForMe,
    bool UnreadReply,
    int HoursUnread,
    SlaState Sla,
    bool IsApprovalHold,
    int Reopened);

/// <summary>
/// The order of a Requester's open requests, by fixed rules, so the model never decides what comes first. What the Requester has to do
/// themselves (answer a question support asked) comes before what is only worth knowing (a reply to read), and that before the rest.
/// </summary>
public static class RequesterAttention
{
    public static (int Score, IReadOnlyList<string> Reasons) Score(RequesterAttentionInput input)
    {
        var score = 0;
        List<string> reasons = [];

        if (input.NeedsMe)
        {
            score += 100 + (Math.Min(input.HoursWaitingForMe, 48) / 2);
            reasons.Add($"Support is waiting for your information{(input.HoursWaitingForMe >= 1 ? $" for {AssistantAttention.Duration(input.HoursWaitingForMe * 60)}" : string.Empty)}");
        }

        if (input.UnreadReply)
        {
            score += 60 + (Math.Min(input.HoursUnread, 24) / 2);
            reasons.Add($"Support wrote and you have not answered{(input.HoursUnread >= 1 ? $" ({AssistantAttention.Duration(input.HoursUnread * 60)} ago)" : string.Empty)}");
        }

        if (input.Sla == SlaState.Overdue)
        {
            score += 25;
            reasons.Add("Past its target time");
        }
        else if (input.Sla == SlaState.AtRisk)
        {
            score += 15;
            reasons.Add("Close to its target time");
        }

        if (input.IsApprovalHold)
        {
            score += 10;
            reasons.Add("Waiting for an approval");
        }

        if (input.Reopened > 0)
        {
            score += 5;
            reasons.Add("Reopened");
        }

        return (score, reasons);
    }
}
