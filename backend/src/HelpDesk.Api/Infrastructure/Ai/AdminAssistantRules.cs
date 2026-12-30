using System.Globalization;
using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The Admin assistant without a model: the basic answer. It recognises what is asked by its words and writes the answer from the overview
/// the code already built (counts, staff, routing gaps, attention list) and from the guide, with the screens worth opening. It never asks to
/// look at more, so it is also what the Admin gets when the model fails or takes too long. It says what it knows and no more.
/// </summary>
public static partial class AdminAssistantRules
{
    private const int MostStaffListed = 5;

    public const string HelpText =
        "I can tell you what needs attention, who is busy or overdue, where requests are stuck, which requests wait for a reply or are asked to be handed over, how routing and approvals stand, and how things work here. Ask me something like \"what needs my attention?\", \"who has the most overdue requests?\" or \"how does assignment work?\".";

    /// <summary>Said before the overview when no rule understood the question: only the AI can answer it.</summary>
    public const string NotUnderstood = "I can only answer that with the AI, which is not available for this question. Here is where things stand:";

    public static AdminTurn Answer(AdminAssistRequest request)
    {
        var question = request.Messages.LastOrDefault(message => message.FromUser)?.Text.Trim().ToLowerInvariant() ?? string.Empty;
        var overview = request.Overview;
        var counts = overview.Counts;

        bool Has(params string[] words) => words.Any(word => AdminGuide.Mentions(question, word));
        string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        string Count(int value, string singular, string plural) => $"{Number(value)} {(value == 1 ? singular : plural)}";

        if (question.Length == 0 || Has("what can you", "help me", "what do you do", "what can i ask") || question is "help" or "hi" or "hello")
        {
            return Say(HelpText, [Link(AdminLinks.Dashboard)]);
        }

        var mentioned = AdminTokens.FirstRequestIn(request.Messages.LastOrDefault(message => message.FromUser)?.Text ?? string.Empty);
        if (mentioned is not null)
        {
            // Who holds one request and why it is late is read from the request itself, which only the model can ask for. The card and the link still get the Admin there.
            var text = $"I can read the details of {mentioned}, such as who holds it and why it is late, only when the AI is available. Open the request for its status, Assignee, SLA clock and history.";
            return new AdminTurn(true, text, [mentioned], [new AdminLink(AdminLinks.Request, mentioned, new Dictionary<string, string>(StringComparer.Ordinal))], []);
        }

        // "How does the SLA work?" and "where do I unlock somebody?" are about how things are done, not about how they stand now.
        if (HowTo().IsMatch(question) && AdminGuide.Find(question) is { } howTo)
        {
            return Say(howTo.Text, howTo.Screen is null ? [] : [Link(howTo.Screen)], howTo.Title);
        }

        if (Has("unassigned", "no assignee", "nobody assigned", "not assigned", "without an assignee"))
        {
            var lines = new List<string> { counts.Unassigned == 0 ? "Every open request has an Assignee." : $"{Count(counts.Unassigned, "open request has", "open requests have")} no Assignee." };
            lines.AddRange(overview.Gaps.Where(gap => gap.Unassigned > 0).Select(gap => $"- {gap.SubCategory}: {Number(gap.Unassigned)} unassigned, {GapNote(gap)}"));
            return Say(lines, [Link(AdminLinks.Requests, ("view", "Unassigned")), Link(AdminLinks.Routing)]);
        }

        if (Has("reassign", "hand over", "hand off", "someone else") && Has("ask", "want", "wish", "who", "which", "any"))
        {
            var text = counts.ReassignAsked switch
            {
                0 => "No Assignee is asking for a request to be reassigned.",
                1 => "1 request has an Assignee who asks for it to be given to someone else. Open it to read why, then reassign it or leave it where it is.",
                _ => $"{Number(counts.ReassignAsked)} requests have an Assignee who asks for them to be given to someone else. Open each to read why, then reassign it or leave it where it is.",
            };
            return Say(text, [Link(AdminLinks.Requests, ("view", "ReassignAsked"))]);
        }

        if (Has("reply", "replies", "replied", "answered", "waiting for the requester", "waiting for requester", "waiting on the requester", "on hold", "third party") && !Has("approv"))
        {
            var lines = new List<string>
            {
                $"{Count(counts.WaitingForRequester, "request is", "requests are")} waiting for the Requester's answer, and {Number(counts.OnThirdParty)} for a third party.",
            };
            if (counts.RequesterReplied > 0)
            {
                lines.Add($"{Count(counts.RequesterReplied, "more is", "more are")} still on hold although the Requester has answered, so {(counts.RequesterReplied == 1 ? "its Assignee" : "their Assignees")} can go on:");
                lines.AddRange(overview.Staff.Where(person => person.RequesterReplied > 0).OrderByDescending(person => person.RequesterReplied).Take(MostStaffListed).Select(person => $"- {person.Who}: {Number(person.RequesterReplied)} answered"));
            }

            var onHold = Link(AdminLinks.Requests, ("status", "BlockedWaitingForApproval"));
            return Say(lines, counts.RequesterReplied > 0 ? [Link(AdminLinks.Requests, ("view", "RequesterReplied")), onHold] : [onHold]);
        }

        if (Has("reopened", "reopen"))
        {
            return Say($"{Count(counts.ReopenedOpen, "open request has", "open requests have")} been reopened before.", [Link(AdminLinks.Requests, ("view", "Reopened"))]);
        }

        if (Has("locked", "locked out"))
        {
            return Say("The Users tab lists the accounts that are locked now. Open one there to unlock it.", [Link(AdminLinks.Users, ("status", "locked"))]);
        }

        if (Has("raised", "created", "resolved", "came in", "closed") && Has("today", "week", "7 days", "how many"))
        {
            var text = $"Today {Number(counts.CreatedToday)} {(counts.CreatedToday == 1 ? "was" : "were")} raised and {Number(counts.ResolvedToday)} resolved. In the last 7 days {Number(counts.CreatedLast7Days)} {(counts.CreatedLast7Days == 1 ? "was" : "were")} raised and {Number(counts.ResolvedLast7Days)} resolved.";
            return Say(text, [Link(AdminLinks.Trends)]);
        }

        if (Has("overdue", "sla", "breach", "at risk", "behind") || question.Split(' ', '?', '.', ',').Contains("late"))
        {
            var lines = new List<string> { $"{Count(counts.Overdue, "request is", "requests are")} overdue and {Count(counts.AtRisk, "is", "are")} at risk." };
            var behind = overview.Staff.Where(person => person.Overdue > 0).OrderByDescending(person => person.Overdue).ThenByDescending(person => person.Open).Take(MostStaffListed).ToList();
            lines.AddRange(behind.Select(person => $"- {person.Who}: {Number(person.Overdue)} overdue, {Number(person.AtRisk)} at risk, {Number(person.Open)} open"));
            return Say(lines, [Link(AdminLinks.Requests, ("view", "Overdue")), Link(AdminLinks.Requests, ("view", "AtRisk"))]);
        }

        if (Has("approval", "approver", "approve"))
        {
            var lines = new List<string>
            {
                $"{Count(counts.WaitingForApproval, "request is", "requests are")} waiting for an approval, {Number(counts.ApprovalsTooLong)} of them for longer than the reminder time.",
            };
            return Say(lines, [Link(AdminLinks.Approvals), Link(AdminLinks.Requests, ("view", "ApprovalWaitingTooLong"))]);
        }

        if (Has("available", "unavailable", "routing", "route", "nobody", "who can take", "gap"))
        {
            var lines = new List<string>();
            var stuck = overview.Gaps.Where(gap => gap.Open > 0 && gap.AvailableAssignees == 0).ToList();
            lines.Add(stuck.Count == 0
                ? "Every sub-category with open requests has an available Assignee."
                : $"{Count(stuck.Count, "sub-category has", "sub-categories have")} open requests and nobody available to take them.");
            lines.AddRange(stuck.Select(gap => $"- {gap.SubCategory}: {GapNote(gap)}, {Number(gap.Open)} open"));
            lines.AddRange(overview.Staff.Where(person => person is { Active: true, Available: false } && person.Role == "Assignee")
                .Select(person => $"- {person.Who} is marked not available and has {Number(person.Open)} open"));
            return Say(lines, [Link(AdminLinks.Routing)]);
        }

        if (Has("workload", "busy", "busiest", "overload", "who has", "who is", "most requests", "capacity", "staff", "assignees"))
        {
            var busiest = overview.Staff.Where(person => person.Open > 0).OrderByDescending(person => person.Open).ThenByDescending(person => person.Overdue).Take(MostStaffListed).ToList();
            var lines = new List<string> { busiest.Count == 0 ? "Nobody has open requests." : $"The busiest {(busiest.Count == 1 ? "person is" : $"{Number(busiest.Count)} people are")}:" };
            lines.AddRange(busiest.Select(person => $"- {person.Who}: {Number(person.Open)} open, {Number(person.Overdue)} overdue, {Number(person.WaitingForRequester)} waiting for the Requester"));
            return Say(lines, [Link(AdminLinks.Dashboard), Link(AdminLinks.Requests, ("view", "Open"))]);
        }

        if (Has("rating", "satisfaction", "feedback", "happy", "unhappy", "stars"))
        {
            var rated = overview.Staff.Where(person => person.RatingsLast30Days > 0 && person.AverageRatingLast30Days is not null).OrderBy(person => person.AverageRatingLast30Days).Take(MostStaffListed).ToList();
            var lines = new List<string> { rated.Count == 0 ? "Nobody has been rated in the last 30 days." : "Average rating in the last 30 days, lowest first:" };
            lines.AddRange(rated.Select(person => $"- {person.Who}: {person.AverageRatingLast30Days!.Value.ToString("0.0", CultureInfo.InvariantCulture)} from {Number(person.RatingsLast30Days)} rating{(person.RatingsLast30Days == 1 ? string.Empty : "s")}"));
            return Say(lines, [Link(AdminLinks.Trends)]);
        }

        var asksForAttention = Has("attention", "first", "today", "how many", "open requests", "stuck", "where do things stand", "wrong", "fire", "urgent", "problem", "issue", "summary", "overview", "status", "going on", "how are we", "worry", "priorit");
        var guide = AdminGuide.Find(question);
        if (guide is not null && !asksForAttention)
        {
            return Say(guide.Text, guide.Screen is null ? [] : [Link(guide.Screen)], guide.Title);
        }

        // The overview itself: what needs attention first, or where things stand. A question that no rule understood gets the same overview, but
        // it says so first, so the Admin is not left to think the overview was the answer.
        var summary = new List<string>();
        if (!asksForAttention)
        {
            summary.Add(NotUnderstood);
        }

        summary.Add(
            $"There {(counts.Open == 1 ? "is" : "are")} {Count(counts.Open, "open request", "open requests")}: {Number(counts.Overdue)} overdue, {Number(counts.AtRisk)} at risk, {Number(counts.Unassigned)} unassigned and {Number(counts.WaitingForApproval)} waiting for an approval.");

        if (overview.Attention.Count == 0)
        {
            summary.Add("Nothing stands out right now.");
        }
        else
        {
            summary.AddRange(overview.Attention.Take(MostStaffListed + 1).Select(item => $"- {item.Text}"));
        }

        return Say(summary, overview.Attention.Select(item => item.Link).Where(link => link is not null).Cast<AdminLink>().Take(AdminLinks.MaxLinks).DefaultIfEmpty(Link(AdminLinks.Dashboard)).ToList());
    }

    /// <summary>A question about how something is done or works. "How are we doing" and "how many" are about how things stand.</summary>
    [GeneratedRegex(@"\b(?:how (?:do|does|can|to|should)|where (?:do i|can i|is the)|can (?:i|an?)|what happens|what does|what is the difference|explain)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HowTo();

    private static string GapNote(AdminGapFacts gap) =>
        gap.LinkedAssignees == 0
            ? "no Assignee is linked to it"
            : gap.AvailableAssignees == 0 ? $"none of its {gap.LinkedAssignees.ToString(CultureInfo.InvariantCulture)} Assignee(s) is available" : $"{gap.AvailableAssignees.ToString(CultureInfo.InvariantCulture)} of {gap.LinkedAssignees.ToString(CultureInfo.InvariantCulture)} Assignee(s) available";

    private static AdminLink Link(string screen, params (string Name, string Value)[] filters) =>
        new(screen, null, filters.ToDictionary(filter => filter.Name, filter => filter.Value, StringComparer.Ordinal));

    private static AdminTurn Say(IEnumerable<string> lines, IReadOnlyList<AdminLink> links, string? title = null) =>
        new(true, string.Join('\n', title is null ? lines : lines.Prepend(title + ":")), [], links, []);

    private static AdminTurn Say(string text, IReadOnlyList<AdminLink> links, string? title = null) => Say([text], links, title);
}
