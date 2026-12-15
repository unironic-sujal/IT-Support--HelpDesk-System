using System.Globalization;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The basic assistant: answers the questions an Assignee asks most from the numbers the code already worked out, with fixed wording.
/// It is what runs when no model is set up or the model fails, so the assistant is always useful, and it cannot say anything the
/// queue does not say. It does not read a question the way a model does: it looks for a few words and otherwise gives an overview.
/// </summary>
public static class AssistantRules
{
    private const int MostListed = 8;
    private const int MostAttention = 5;

    private static readonly string[] Fixed =
    [
        "works now", "working now", "it works", "is working", "fixed", "resolved", "solved", "sorted", "all good", "all set",
        "no longer", "not needed", "no need", "you can close", "please close", "can be closed", "thank you, that", "thanks, that",
    ];

    public static AssistantTurn Answer(AssistantRequest request)
    {
        var question = request.Messages.LastOrDefault(message => message.FromUser)?.Text.ToLowerInvariant() ?? string.Empty;
        var workspace = request.Workspace;
        var open = workspace.Open;

        bool Mentions(params string[] words) => words.Any(question.Contains);

        if (Mentions("approval", "approve", "approver"))
        {
            var items = open.Where(ticket => ticket.Status == "Waiting for Approval").ToList();
            return Listed("Waiting for an approval", "Nothing of yours is waiting for an approval.", items, ticket => ticket.WaitingOn ?? "waiting for an approval");
        }

        if (Mentions("resolved", "solved", "fixed", "done") && Mentions("not", "still", "yet", "haven't", "havent", "but", "forgot"))
        {
            var items = open.Where(ticket => ticket.Notes.LastOrDefault(note => note.Voice == ThreadVoice.Requester) is { } note
                && ticket.WaitingForMyReply
                && Fixed.Any(phrase => note.Text.Contains(phrase, StringComparison.OrdinalIgnoreCase))).ToList();
            return Listed(
                "The requester's last message says it may be fixed, but the request is still open",
                "No open request has a last message from the requester that says the problem is gone.",
                items,
                ticket => $"the requester wrote \"{Clip(ticket.Notes.Last(note => note.Voice == ThreadVoice.Requester).Text, 80)}\"");
        }

        if (Mentions("today") && Mentions("assigned", "dropped", "came in", "arrived", "new request", "new ticket", "tickets", "requests"))
        {
            var items = open.Where(ticket => ticket.AssignedToday).ToList();
            return Listed("Assigned to you today", "Nothing was assigned to you today.", items, ticket => $"{ticket.Priority} priority, {Lower(ticket.Status)}{Latest(ticket)}");
        }

        if (Mentions("message", "comment", "repl", "wrote", "response", "responded", "unread", "update"))
        {
            var items = open.Where(ticket => ticket.Notes.Any(note => note.IsNew)).ToList();
            return Listed(
                "New messages since you last wrote",
                "There is nothing new. You are up to date on every open request.",
                items,
                ticket => $"\"{Clip(ticket.Notes.Last(note => note.IsNew).Text, 90)}\" ({ticket.Notes.Last(note => note.IsNew).When})");
        }

        if (Mentions("overdue", "late", "breach", "sla", "at risk", "deadline", "due"))
        {
            var items = open.Where(ticket => ticket.Sla is SlaState.Overdue or SlaState.AtRisk).ToList();
            return Listed("Overdue or at risk", "Nothing is overdue or at risk.", items, ticket => ticket.DueText);
        }

        if (Mentions("how many", "count", "total", "number of"))
        {
            var counts = workspace.Counts;
            return new AssistantTurn(
                true,
                $"You have {Format(counts.Open)} open requests: {Format(counts.New)} new, {Format(counts.InProgress)} in progress, {Format(counts.WaitingForApproval)} waiting for an approval and {Format(counts.OtherHolds)} on another hold. "
                    + $"{Format(counts.Overdue)} overdue, {Format(counts.AtRisk)} at risk, {Format(counts.WaitingForMyReply)} waiting for your reply.",
                [],
                [],
                null);
        }

        if (Mentions("first", "attention", "urgent", "priorit", "important", "focus", "start with", "where do i start", "what should i", "most"))
        {
            return Attention(open, "Start with these");
        }

        return Overview(workspace);
    }

    private static AssistantTurn Overview(AssistantWorkspace workspace)
    {
        var counts = workspace.Counts;
        if (counts.Open == 0)
        {
            return new AssistantTurn(true, "You have no open requests right now.", [], [], null);
        }

        var summary = $"You have {Format(counts.Open)} open requests: {Format(counts.Overdue)} overdue, {Format(counts.AtRisk)} at risk, {Format(counts.WaitingForMyReply)} waiting for your reply and {Format(counts.AssignedToday)} assigned today.";
        var top = Attention(workspace.Open, "Start with these");
        return new AssistantTurn(true, $"{summary}\n{top.Answer}", top.References, [], null);
    }

    private static AssistantTurn Attention(IReadOnlyList<AssistantTicket> open, string lead)
    {
        var items = open.Take(MostAttention).ToList();
        if (items.Count == 0)
        {
            return new AssistantTurn(true, "You have no open requests right now.", [], [], null);
        }

        var lines = items.Select(ticket => $"- {ticket.Handle} {Clip(ticket.Title, 60)}: {string.Join("; ", ticket.Reasons.Take(3))}");
        return new AssistantTurn(true, $"{lead}:\n{string.Join('\n', lines)}", items.Select(ticket => ticket.Handle).ToList(), [], null);
    }

    private static AssistantTurn Listed(string lead, string none, IReadOnlyList<AssistantTicket> items, Func<AssistantTicket, string> detail)
    {
        if (items.Count == 0)
        {
            return new AssistantTurn(true, none, [], [], null);
        }

        var shown = items.Take(MostListed).ToList();
        var lines = shown.Select(ticket => $"- {ticket.Handle} {Clip(ticket.Title, 60)}: {detail(ticket)}").ToList();
        if (items.Count > shown.Count)
        {
            lines.Add($"- and {Format(items.Count - shown.Count)} more.");
        }

        return new AssistantTurn(true, $"{lead} ({Format(items.Count)}):\n{string.Join('\n', lines)}", shown.Select(ticket => ticket.Handle).ToList(), [], null);
    }

    private static string Latest(AssistantTicket ticket) =>
        ticket.Notes.LastOrDefault(note => note.IsNew) is { } note ? $"; new message: \"{Clip(note.Text, 70)}\"" : string.Empty;

    private static string Lower(string value) => value.ToLowerInvariant();

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Clip(string value, int length)
    {
        var text = AiText.Clean(value, 400).Replace('\n', ' ');
        return text.Length > length ? text[..length].TrimEnd() + "..." : text;
    }
}
