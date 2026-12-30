using System.Globalization;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The basic assistant for a Requester: answers the questions people ask most from the numbers the code already worked out, with fixed
/// wording. It runs when no model is set up or the model fails, so the assistant is always useful, and it cannot say anything the
/// requests do not say. It looks for a few words and otherwise gives an overview. How something works is answered by
/// <see cref="RequesterHowTo"/>.
/// </summary>
public static class RequesterAssistantRules
{
    private const int MostListed = 8;
    private const int MostToRateListed = 3;
    private const int MostToDecideListed = 3;

    public static AssistantTurn Answer(RequesterAssistRequest request)
    {
        var question = request.Messages.LastOrDefault(message => message.FromUser)?.Text.ToLowerInvariant() ?? string.Empty;
        var workspace = request.Workspace;
        var open = workspace.Open;

        bool Mentions(params string[] words) => words.Any(question.Contains);

        // How something works comes first: "how do I change my password" is not a fault, and "can I reopen it" is not a wish for a new request.
        if (RequesterHowTo.Answer(question) is { } how)
        {
            return new AssistantTurn(true, how, [], [], null);
        }

        // Someone who wants something new is pointed to the page that raises it, whatever else the words say.
        if (WantsNewRequest(question))
        {
            if (Mentions("how long", "how soon", "when will", "turnaround"))
            {
                return Targets(workspace) with { SuggestNewRequest = true };
            }

            if (RequesterHowTo.IsForgottenPassword(question))
            {
                return new AssistantTurn(true, $"{NewRequestText} {RequesterHowTo.ForgottenPassword}", [], [], null, true);
            }

            var asksHow = Mentions("how do i", "how to", "how can i", "what do i need", "what information", "what should i");
            return new AssistantTurn(true, asksHow ? $"{NewRequestText} {TargetLine(workspace)}".TrimEnd() : NewRequestText, [], [], null, true);
        }

        if (Mentions("should i approve", "should i reject", "shall i approve", "do i approve", "can i approve", "approve this", "approve it", "approve that", "approve [req", "reject this", "reject it", "reject [req"))
        {
            return ToDecide(workspace, question);
        }

        if (Mentions("my decision", "decide", "to approve", "for me to approve", "need my approval", "waiting for me", "my approval", "approve anything"))
        {
            return Listed(
                "Waiting for your decision",
                "Nothing is waiting for your decision.",
                workspace.ToDecide,
                ticket => $"asked by {ticket.AskedBy}, waiting since {ticket.Since}{(ticket.ToDecide is { Reason.Length: > 0 } facts ? $"; reason: \"{Clip(facts.Reason, 90)}\"" : string.Empty)}");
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
                ticket => Quote(ticket.Notes.Last(note => note.IsNew), 90));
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
        "lost my password", "remember my password", "unlock my account", "account is locked",
        "no internet", "no wifi", "blue screen", "virus", "malware", "jammed", "not printing",
    ];

    private static AssistantTurn Overview(RequesterWorkspace workspace)
    {
        var counts = workspace.Counts;
        if (counts.Open == 0)
        {
            return new AssistantTurn(true, Summary(counts), [], [], null);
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
            return "You have no open requests right now." + Decisions(counts);
        }

        var text = $"You have {Format(counts.Open)} open {(counts.Open == 1 ? "request" : "requests")}: {Format(counts.New)} new, {Format(counts.InProgress)} in progress, "
            + $"{Format(counts.WaitingForApproval)} waiting for an approval and {Format(counts.WaitingForMe + counts.OtherHolds)} on hold. ";
        text += counts.WaitingForMe > 0 ? $"Support is waiting for your information on {Format(counts.WaitingForMe)}." : "Support is not waiting for anything from you.";
        return text + Decisions(counts);
    }

    private static string Decisions(RequesterCounts counts) => counts.ToDecide switch
    {
        0 => string.Empty,
        1 => " 1 request is waiting for your decision.",
        _ => $" {Format(counts.ToDecide)} requests are waiting for your decision.",
    };

    /// <summary>The facts an approver decides on, for the request they named or for all of them. The decision itself is always left to them.</summary>
    private static AssistantTurn ToDecide(RequesterWorkspace workspace, string question)
    {
        if (workspace.ToDecide.Count == 0)
        {
            return new AssistantTurn(true, "Nothing is waiting for your decision.", [], [], null);
        }

        var named = workspace.ToDecide.Where(ticket => question.Contains(ticket.Handle, StringComparison.OrdinalIgnoreCase)
            || (ticket.AskedBy is { Length: > 0 } person && question.Contains(person, StringComparison.OrdinalIgnoreCase))).ToList();
        var shown = (named.Count > 0 ? named : workspace.ToDecide).Take(MostToDecideListed).ToList();

        var lines = new List<string> { "The decision is yours: I can only show what was asked. You approve or reject on the Pending Approvals page." };
        foreach (var ticket in shown)
        {
            lines.Add($"- {ticket.Handle} {Clip(ticket.Title, 60)}: asked by {ticket.AskedBy}, waiting since {ticket.Since}");
            if (ticket.ToDecide is not { } facts)
            {
                continue;
            }

            lines.Add($"  Reason: {Clip(facts.Reason, 200)}");
            if (facts.Facts.Count > 0)
            {
                lines.Add($"  Details: {string.Join("; ", facts.Facts.Select(fact => Clip(fact, 160)))}");
            }

            if (facts.Note is not null)
            {
                lines.Add($"  Note to you: {Clip(facts.Note, 200)}");
            }
        }

        var more = (named.Count > 0 ? named.Count : workspace.ToDecide.Count) - shown.Count;
        if (more > 0)
        {
            lines.Add($"- and {Format(more)} more.");
        }

        return new AssistantTurn(true, string.Join('\n', lines), shown.Select(ticket => ticket.Handle).ToList(), [], null);
    }

    private static string Quote(AssistantNote note, int length) =>
        $"\"{Clip(note.Text, length)}\" ({note.When}{(note.About is null ? string.Empty : $", {note.About}")})";

    /// <summary>An approver's note is worth reading but asks for nothing, so it does not make a request one that needs the person.</summary>
    private static bool AsksForAnAnswer(AssistantNote note) => note.IsNew && note.About != AiWords.About(CommentKind.Approval, null);

    private static AssistantTurn NeedsYou(RequesterWorkspace workspace)
    {
        var lines = new List<string>();
        var handles = new List<string>();

        foreach (var ticket in workspace.Open.Where(ticket => ticket.NeedsMe || ticket.Notes.Any(AsksForAnAnswer)).Take(MostListed))
        {
            var question = ticket.Notes.LastOrDefault(AsksForAnAnswer);
            lines.Add($"- {ticket.Handle} {Clip(ticket.Title, 60)}: {string.Join("; ", ticket.Reasons.Take(ticket.NeedsMe ? 1 : 2))}{(question is null ? string.Empty : $": \"{Clip(question.Text, 90)}\"")}");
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
