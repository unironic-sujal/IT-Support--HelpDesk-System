using System.Globalization;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The basic assistant: answers the questions an Assignee asks most from the numbers the code already worked out, with fixed wording.
/// It is what runs when no model is set up or the model fails, so the assistant is always useful, and it cannot say anything the
/// queue does not say. It does not read a question the way a model does: it looks for a few words and otherwise gives an overview. A question
/// about how something is done gets the steps, with the names of the buttons on the page.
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

        // The start of a word, so "rated" is not found in "migrated".
        var spaced = $" {question.Replace('"', ' ').Replace('(', ' ')}";
        bool Word(params string[] words) => words.Any(word => spaced.Contains($" {word}", StringComparison.Ordinal));

        var asksHow = Mentions("how do i", "how can i", "how to", "how does", "where do i", "where can i", "what happens")
            || Word("mean")
            || (Word("can i ") && !Mentions("can i see", "can i get", "can i have", "can i find"));
        if (asksHow && HowTo(Word, workspace) is { } steps)
        {
            return Plain(steps);
        }

        if (Word("reassign") || Mentions("hand over", "someone else"))
        {
            var items = open.Where(ticket => ticket.Reassign is not null).ToList();
            return Listed(
                "You asked for these to be reassigned, and no Admin has decided yet",
                "You have not asked for any open request to be reassigned. On the request page, \"Ask to reassign\" asks the Admins.",
                items,
                ticket => $"since {ticket.Reassign!.Since}, because \"{Clip(ticket.Reassign.Reason, 80)}\"",
                total: workspace.Counts.ReassignAsked);
        }

        if (Word("availab", "unavailab", "sub-categor", "subcategor", "automatically")
            || (Mentions("new request", "new ticket", "new work") && Mentions("why", "getting", "do i get", "come to me", "receiv")))
        {
            return Plain(Availability(workspace.Self));
        }

        if (Mentions("approval", "approve", "approver"))
        {
            var items = open.Where(ticket => ticket.Status == "Waiting for Approval").ToList();
            return Listed("Waiting for an approval", "Nothing of yours is waiting for an approval.", items, ticket => ticket.WaitingOn ?? "waiting for an approval", total: workspace.Counts.WaitingForApproval);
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

        if (Mentions("waiting for me", "waiting on me", "waiting for my", "not answered", "haven't answered", "havent answered", "have i answered", "need to reply", "should i reply", "reply to first"))
        {
            var items = open.Where(ticket => ticket.WaitingForMyReply).ToList();
            return Listed("Waiting for you: the requester wrote last", "No requester is waiting for your reply.", items, ticket => Quoted(ticket), total: workspace.Counts.WaitingForMyReply);
        }

        if (Word("answer"))
        {
            var items = open.Where(ticket => ticket.HoldAnswered).ToList();
            return Listed(
                "Answered by the requester, so work can resume",
                "No requester has answered yet on a request you put on hold for information.",
                items,
                ticket => Quoted(ticket),
                total: workspace.Counts.HoldsAnswered);
        }

        if (Mentions("today") && Mentions("assigned", "dropped", "came in", "arrived", "new request", "new ticket", "tickets", "requests"))
        {
            var items = open.Where(ticket => ticket.AssignedToday).ToList();
            return Listed("Assigned to you today", "Nothing was assigned to you today.", items, ticket => $"{ticket.Priority} priority, {Lower(ticket.Status)}{Latest(ticket)}", total: workspace.Counts.AssignedToday);
        }

        if (Word("rating", "rated", "feedback"))
        {
            var items = workspace.Resolved.Where(ticket => ticket.Rating is not null).Take(MostListed).ToList();
            return Listed(
                "The latest ratings of requests you resolved",
                $"None of the requests you resolved in the last {Format(workspace.ResolvedDays)} days has a rating.",
                items,
                ticket => $"{Format(ticket.Rating!.Value)} of 5{(string.IsNullOrWhiteSpace(ticket.Feedback) ? string.Empty : $", \"{Clip(ticket.Feedback, 90)}\"")}",
                counted: false);
        }

        if (Mentions("did i resolve", "i resolved", "have i resolved", "resolved lately", "resolved recently", "resolved this week"))
        {
            return Listed(
                $"The latest you resolved, from the last {Format(workspace.ResolvedDays)} days",
                $"You resolved nothing in the last {Format(workspace.ResolvedDays)} days.",
                workspace.Resolved.Take(MostListed).ToList(),
                ticket => $"resolved {ticket.Resolved}{(ticket.Rating is { } score ? $", rated {Format(score)} of 5" : string.Empty)}",
                counted: false);
        }

        if (Word("hold", "on hold", "blocked", "paused", "third party", "waiting on"))
        {
            var items = open.Where(ticket => ticket.WaitingOn is not null).ToList();
            return Listed("On hold", "Nothing of yours is on hold.", items, ticket => ticket.HoldAnswered ? "the requester answered, so work can resume" : $"waiting on {ticket.WaitingOn}", total: workspace.Counts.WaitingForApproval + workspace.Counts.OtherHolds);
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
            return Listed("Overdue or at risk", "Nothing is overdue or at risk.", items, ticket => ticket.DueText, total: workspace.Counts.Overdue + workspace.Counts.AtRisk);
        }

        if (Mentions("how many", "count", "total", "number of"))
        {
            var counts = workspace.Counts;
            return new AssistantTurn(
                true,
                $"You have {OpenRequests(counts.Open)}: {Format(counts.New)} new, {Format(counts.InProgress)} in progress, {Format(counts.WaitingForApproval)} waiting for an approval and {Format(counts.OtherHolds)} on another hold. "
                    + $"{Format(counts.Overdue)} overdue, {Format(counts.AtRisk)} at risk, {Format(counts.WaitingForMyReply)} waiting for your reply."
                    + (counts.HoldsAnswered == 0 ? string.Empty : $" The requester has answered on {Format(counts.HoldsAnswered)} that {(counts.HoldsAnswered == 1 ? "is" : "are")} still on hold."),
                [],
                [],
                null);
        }

        if (Mentions("not started", "new request", "new ticket"))
        {
            var items = open.Where(ticket => ticket.Status == "New").ToList();
            return Listed("New and not started", "You have started every request you have.", items, ticket => $"{ticket.Priority} priority, {ticket.DueText}", total: workspace.Counts.New);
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
            return Plain(workspace.Self is { GetsNewRequests: false } self ? $"You have no open requests right now. {Availability(self)}" : "You have no open requests right now.");
        }

        var summary = $"You have {OpenRequests(counts.Open)}: {Format(counts.Overdue)} overdue, {Format(counts.AtRisk)} at risk, {Format(counts.WaitingForMyReply)} waiting for your reply and {Format(counts.AssignedToday)} assigned today.";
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

    /// <summary>The steps for something an Assignee does, or null when the question is about none of these.</summary>
    private static string? HowTo(Func<string[], bool> word, AssistantWorkspace workspace)
    {
        if (word(["reassign", "hand over", "give", "someone else"]))
        {
            return "Open the request and choose \"Ask to reassign\", then say why. The Admins read the reason, the requester does not. The request and its clock stay with you until an Admin decides.";
        }

        if (word(["password"]))
        {
            return "Use the key button at the top of the page to change your own password. If you cannot sign in, use \"Forgot your password?\" on the sign-in page.";
        }

        if (word(["availab", "unavailab", "sub-categor", "subcategor", "assigned", "assignment"]))
        {
            return $"New requests go to an available Assignee who handles the sub-category and has the fewest open requests. Only an Admin changes who is available and who handles what. {Availability(workspace.Self)}";
        }

        if (word(["reopen"]))
        {
            return "A requester or an Admin can reopen a resolved request and says why. It goes back to In Progress with you, the clock runs again and the reason is in the conversation. A request closed by a rejected approval cannot be reopened.";
        }

        if (word(["hold", "pause", "resume", "approval"]))
        {
            return "On a request that is In Progress choose \"Put on hold\" and a reason: information from the requester, a third party, or an Admin's approval. The clock stops. When the requester has answered, or the third party is done, choose \"Resume work\". After an approval the request carries on by itself.";
        }

        if (word(["resolve", "close"]))
        {
            return "On a request that is In Progress choose \"Resolve request\" and describe what you did; the requester reads it. A New request is started first with \"Start work\", and one on hold is resumed first.";
        }

        if (word(["file", "attach", "screenshot"]))
        {
            return "Add files on the request page until the request is resolved. You can remove a file you added yourself until then; an Admin can remove any file.";
        }

        if (word(["priority"]))
        {
            return "Change the priority on the request page and say why. It cannot go below the lowest priority the sub-category allows, and the deadline follows the new priority.";
        }

        if (word(["note", "reply", "draft", "catch", "comment", "message"]))
        {
            return "Under the conversation on the request page, write a \"Public reply\" for the requester or an \"Internal note\" that only support staff see. \"Draft a reply\" writes a draft you can change, and \"Catch me up\" sums up a long conversation.";
        }

        if (word(["sla", "service level", "deadline", "at risk", "overdue", "due", "clock"]))
        {
            var targets = workspace.SlaTargets.Count == 0 ? string.Empty : $" The targets are: {string.Join(", ", workspace.SlaTargets)}.";
            return $"Each request has a target time set by its priority. At risk means most of it is used, and overdue means all of it is. The clock runs while a request is New or In Progress and stops while it is on hold. You get an email and a bell line at each of the two moments.{targets}";
        }

        return null;
    }

    private static string Availability(AssistantSelf? self) => self switch
    {
        null => "The top of the Assigned Requests page shows whether new requests come to you.",
        { IsAvailable: false } => "You are marked as not available, so new requests are not assigned to you automatically. You keep the ones you have, and an Admin can still give you one. Ask an Admin if this should change.",
        { SubCategories.Count: 0 } => "No sub-categories are linked to you, so new requests are not assigned to you automatically. Ask an Admin to link you.",
        _ => $"You are available. New requests can be assigned to you for: {string.Join(", ", self.SubCategories)}.",
    };

    private static AssistantTurn Plain(string text) => new(true, text, [], [], null);

    /// <summary>The last thing the requester wrote, and when.</summary>
    private static string Quoted(AssistantTicket ticket) =>
        ticket.Notes.LastOrDefault(note => note.Voice == ThreadVoice.Requester) is { } note ? $"\"{Clip(note.Text, 90)}\" ({note.When})" : "the requester wrote last";

    private static string OpenRequests(int count) => $"{Format(count)} open {(count == 1 ? "request" : "requests")}";

    /// <param name="counted">False when the list may be only the latest few, so no number is given for it.</param>
    /// <param name="total">How many there are in the whole queue. A long queue is cut to the most pressing requests, so the list may hold fewer.</param>
    private static AssistantTurn Listed(string lead, string none, IReadOnlyList<AssistantTicket> items, Func<AssistantTicket, string> detail, bool counted = true, int total = 0)
    {
        var all = Math.Max(total, items.Count);
        if (items.Count == 0)
        {
            return Plain(all == 0 ? none : $"{lead} ({Format(all)}): none of them is among your most pressing requests, which are the ones I can list. The Assigned Requests page shows them all.");
        }

        var shown = items.Take(MostListed).ToList();
        var lines = shown.Select(ticket => $"- {ticket.Handle} {Clip(ticket.Title, 60)}: {detail(ticket)}").ToList();
        if (all > shown.Count)
        {
            lines.Add($"- and {Format(all - shown.Count)} more.");
        }

        return new AssistantTurn(true, $"{lead}{(counted ? $" ({Format(all)})" : string.Empty)}:\n{string.Join('\n', lines)}", shown.Select(ticket => ticket.Handle).ToList(), [], null);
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
