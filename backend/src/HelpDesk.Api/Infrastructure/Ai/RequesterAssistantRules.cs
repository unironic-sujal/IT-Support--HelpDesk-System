using System.Globalization;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The basic assistant for a Requester: answers the questions people ask most from the numbers the code already worked out, with fixed
/// wording. It runs when no model is set up or the model fails, so the assistant is always useful, and it cannot say anything the
/// requests do not say. It looks for a few words and otherwise gives an overview.
/// </summary>
public static class RequesterAssistantRules
{
    private const int MostListed = 8;
    private const int MostToRateListed = 3;

    public static AssistantTurn Answer(RequesterAssistRequest request)
    {
        var question = request.Messages.LastOrDefault(message => message.FromUser)?.Text.ToLowerInvariant() ?? string.Empty;
        var workspace = request.Workspace;
        var open = workspace.Open;

        bool Mentions(params string[] words) => words.Any(question.Contains);

        // Someone who wants something new is pointed to the page that raises it, whatever else the words say.
        if (WantsNewRequest(question))
        {
            if (Mentions("how long", "how soon", "when will", "turnaround"))
            {
                return Targets(workspace) with { SuggestNewRequest = true };
            }

            var how = Mentions("how do i", "how to", "how can i", "what do i need", "what information", "what should i");
            return new AssistantTurn(true, how ? $"{NewRequestText} {TargetLine(workspace)}".TrimEnd() : NewRequestText, [], [], null, true);
        }

        if (Mentions("my decision", "decide", "to approve", "for me to approve", "need my approval", "waiting for me", "my approval", "approve anything"))
        {
            return Listed(
                "Waiting for your decision",
                "Nothing is waiting for your decision.",
                workspace.ToDecide,
                ticket => $"asked by {ticket.AskedBy}, waiting since {ticket.Since}");
        }

        if (Mentions("approval", "approve", "approver", "authoris", "authoriz"))
        {
            var items = open.Where(ticket => ticket.Status == "Waiting for Approval").ToList();
            return Listed("Waiting for an approval", "None of your requests is waiting for an approval.", items, ticket => ticket.WaitingOn ?? "waiting for an approval");
        }

        if (Mentions("do i need", "anything for me", "to do", "action", "what should i", "my turn", "waiting on me", "need from me", "needs me", "my input", "my reply"))
        {
            return NeedsYou(workspace);
        }

        if (Mentions("repl", "message", "comment", "wrote", "response", "responded", "unread", "news", "heard", "update from"))
        {
            var items = open.Where(ticket => ticket.Notes.Any(note => note.IsNew)).ToList();
            return Listed(
                "Support has written since you last did",
                "There is nothing new. Support has not written since your last message on any open request.",
                items,
                ticket => $"\"{Clip(ticket.Notes.Last(note => note.IsNew).Text, 90)}\" ({ticket.Notes.Last(note => note.IsNew).When})");
        }

        if (Mentions("resolved", "closed", "finished", "completed", "fixed", "rating", "rated", "rate it", "rate my", "to rate"))
        {
            return Listed(
                $"Resolved in the last {Format(workspace.ResolvedDays)} days",
                "None of your requests was resolved lately.",
                workspace.Resolved,
                ticket => $"{ticket.Resolved}; {(ticket.Rating is { } score ? $"you rated it {Format(score)} of 5" : ticket.CanRate ? "you can still rate it" : "not rated")}");
        }

        if (Mentions("how long", "how soon", "take", "when will", "eta", "expected", "target", "turnaround"))
        {
            return Targets(workspace);
        }

        if (Mentions("ask for", "how do i get", "how can i get", "how to get", "how do i request", "how do i ask", "what do i need to get"))
        {
            return new AssistantTurn(true, $"{NewRequestText} {TargetLine(workspace)}".TrimEnd(), [], [], null, true);
        }

        if (Mentions("overdue", "late", "delay", "behind", "breach", "deadline", "due", "at risk"))
        {
            var items = open.Where(ticket => ticket.Sla is SlaState.Overdue or SlaState.AtRisk).ToList();
            return Listed("Past or close to their target time", "None of your requests is past or close to its target time.", items, ticket => ticket.DueText);
        }

        if (Mentions("how many", "count", "total", "number of"))
        {
            return new AssistantTurn(true, Summary(workspace.Counts), [], [], null);
        }

        return Overview(workspace);
    }

    private const string NewRequestText =
        "I cannot raise a request myself, but it takes a minute: use the button below. A chat there asks for what is needed and fills the form for you.";

    /// <summary>
    /// The person asks to raise a request, describes a fault or says what they need. A question about the requests they already have (a
    /// status, an approval, a reply) is not one, unless it says outright to raise or open something.
    /// </summary>
    internal static bool WantsNewRequest(string question)
    {
        var text = question.ToLowerInvariant();

        bool Mentions(string[] words) => words.Any(text.Contains);

        if (Mentions(Raising))
        {
            return true;
        }

        if (Mentions(AboutOwnRequests))
        {
            return false;
        }

        return Mentions(NewThings) || Mentions(Wishes) || Mentions(Faults);
    }

    private static readonly string[] Raising =
    [
        "raise a", "raise an", "raise new", "raise one", "raise another", "raise it", "to raise", "log a ticket", "log a request", "log a new",
        "open a ticket", "open a request", "open a new", "create a ticket", "create a request", "create a new", "submit a ticket", "submit a request",
        "submit a new", "make a request", "make a new request", "file a ticket", "file a request", "put in a request",
    ];

    private static readonly string[] NewThings = ["new request", "new ticket", "another request", "another ticket"];

    // These are about requests the person already has, so a word such as "need" or "not working" there is not a new wish.
    private static readonly string[] AboutOwnRequests =
    [
        "[req_", "my request", "my ticket", "status", "overdue", "resolved", "closed", "approv", "decision", "decide", "rate it", "rate my", "to rate",
        "rating", "rated", "reopen", "reply", "replied", "replies", "response", "responded", "waiting", "progress", "update on", "any update", "updates",
        "any news", "unread", "open request", "how many", "any request",
    ];

    private static readonly string[] Wishes =
    [
        "i need access", "i need vpn", "i need a ", "i need an ", "i need new", "i need my", "i need some", "i want access", "i want a ", "i want an ",
        "i want new", "i would like", "i'd like", "can i get", "could i get", "can i have", "could i have", "give me access", "get access", "vpn access",
        "access to", "access for", "need access", "want access", "request access",
    ];

    private static readonly string[] Faults =
    [
        "not working", "isn't working", "isnt working", "is not working", "stopped working", "doesn't work", "doesnt work", "does not work", "won't", "wont ",
        "not turning on", "not starting", "not loading", "not connecting", "broken", "cracked", "can't", "cant ", "cannot", "unable to", "crash", "freez",
        "frozen", "error", "too slow", "very slow", "is slow", "locked out", "forgot my password", "forgot password", "reset my password", "password reset",
        "no internet", "no wifi", "blue screen", "virus", "malware", "jammed", "not printing",
    ];

    private static AssistantTurn Overview(RequesterWorkspace workspace)
    {
        var counts = workspace.Counts;
        if (counts.Open == 0 && counts.ToDecide == 0)
        {
            return new AssistantTurn(true, "You have no open requests right now.", [], [], null);
        }

        var items = workspace.Open.Take(MostListed).ToList();
        var lines = items.Select(ticket => $"- {ticket.Handle} {Clip(ticket.Title, 60)}: {ticket.Status}, {ticket.DueText}{(ticket.Assignee is null ? string.Empty : $", with {ticket.Assignee}")}").ToList();
        if (workspace.Open.Count > items.Count)
        {
            lines.Add($"- and {Format(workspace.Open.Count - items.Count)} more.");
        }

        var text = Summary(counts) + (lines.Count == 0 ? string.Empty : "\n" + string.Join('\n', lines));
        return new AssistantTurn(true, text, items.Select(ticket => ticket.Handle).ToList(), [], null);
    }

    private static string Summary(RequesterCounts counts)
    {
        if (counts.Open == 0)
        {
            return "You have no open requests right now.";
        }

        var text = $"You have {Format(counts.Open)} open requests: {Format(counts.New)} new, {Format(counts.InProgress)} in progress, "
            + $"{Format(counts.WaitingForApproval)} waiting for an approval and {Format(counts.WaitingForMe + counts.OtherHolds)} on hold. ";
        text += counts.WaitingForMe > 0 ? $"Support is waiting for your information on {Format(counts.WaitingForMe)}." : "Support is not waiting for anything from you.";
        return text;
    }

    private static AssistantTurn NeedsYou(RequesterWorkspace workspace)
    {
        var lines = new List<string>();
        var handles = new List<string>();

        foreach (var ticket in workspace.Open.Where(ticket => ticket.NeedsMe || ticket.Notes.Any(note => note.IsNew)).Take(MostListed))
        {
            lines.Add($"- {ticket.Handle} {Clip(ticket.Title, 60)}: {string.Join("; ", ticket.Reasons.Take(2))}");
            handles.Add(ticket.Handle);
        }

        // Rating is a nicety, not a duty, so a long list of requests nobody rated is cut short.
        var toRate = workspace.Resolved.Where(ticket => ticket.CanRate).ToList();
        foreach (var ticket in toRate.Take(MostToRateListed))
        {
            lines.Add($"- {ticket.Handle} {Clip(ticket.Title, 60)}: resolved, and you can rate it or reopen it if it is not fixed");
            handles.Add(ticket.Handle);
        }

        if (toRate.Count > MostToRateListed)
        {
            var more = toRate.Count - MostToRateListed;
            lines.Add($"- and {Format(more)} more resolved {(more == 1 ? "request" : "requests")} you can still rate.");
        }

        foreach (var ticket in workspace.ToDecide.Take(MostListed))
        {
            lines.Add($"- {ticket.Handle} {Clip(ticket.Title, 60)}: waiting for your decision, asked by {ticket.AskedBy}");
            handles.Add(ticket.Handle);
        }

        return lines.Count == 0
            ? new AssistantTurn(true, "Nothing needs you right now. Support is not waiting for anything from you.", [], [], null)
            : new AssistantTurn(true, $"These need you:\n{string.Join('\n', lines)}", handles.Distinct(StringComparer.Ordinal).Take(AssistantChecks.MaxReferences).ToList(), [], null);
    }

    private static AssistantTurn Targets(RequesterWorkspace workspace)
    {
        if (workspace.Catalogue.Count == 0)
        {
            return new AssistantTurn(true, "I do not have the target times just now.", [], [], null);
        }

        var lines = workspace.Catalogue.Select(item => $"- {item.Name}: {item.DefaultPriority} priority, aimed at {item.Target}{(item.Needs.Contains("approval", StringComparison.OrdinalIgnoreCase) ? ", after an approval" : string.Empty)}");
        return new AssistantTurn(true, $"The time support aims for, by kind of request (the clock starts when someone takes it on and stops while it waits for you or an approval):\n{string.Join('\n', lines)}", [], [], null);
    }

    private static string TargetLine(RequesterWorkspace workspace) =>
        workspace.Catalogue.Count == 0 ? string.Empty : "Ask me \"how long will it take\" for the time support aims for each kind of request.";

    private static AssistantTurn Listed(string lead, string none, IReadOnlyList<RequesterTicket> items, Func<RequesterTicket, string> detail)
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

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Clip(string value, int length)
    {
        var text = AiText.Clean(value, 400).Replace('\n', ' ');
        return text.Length > length ? text[..length].TrimEnd() + "..." : text;
    }
}
