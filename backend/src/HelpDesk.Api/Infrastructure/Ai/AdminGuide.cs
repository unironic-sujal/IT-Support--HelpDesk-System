namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// What an Admin may ask about how the help desk works, written once. The model reads all of it as part of its instruction, and the basic
/// answer (no model) picks the topic whose words appear in the question. It states only what the application really does, so a change to
/// the application is a change here, and the tests keep the topics from going stale by checking each one is found by its own words.
/// </summary>
public static class AdminGuide
{
    public sealed record Topic(string Title, string[] Words, string Text, string? Screen = null);

    public static readonly IReadOnlyList<Topic> Topics =
    [
        new(
            "Statuses and holds",
            ["status", "hold", "blocked", "waiting", "resume", "reopen", "resolve"],
            "A request is New (assigned, not started), In Progress, Blocked / Waiting or Resolved. Blocked / Waiting always has a reason: Approval (an approver decides, and the request carries on by itself afterwards), Information (waiting for the Requester's answer) or Third party. A blocked request cannot go straight to Resolved: it is resumed to In Progress first. A resolved request can be reopened by its Requester, except one closed because its approval was rejected.",
            AdminLinks.Requests),
        new(
            "How a request gets its Assignee",
            ["assign", "assigned", "who gets", "auto", "automatic", "least busy", "reassign", "routing", "route", "unavailable", "available", "nobody"],
            "A new request goes automatically to the available Assignee who is linked to its sub-category and has the fewest open requests; a tie goes to the Assignee who was given a request least recently. If nobody is available, the request stays New and unassigned and the Admins are emailed. Admins link sub-categories to Assignees and mark Assignees available or not on Assignee Routing, and assign or reassign from the request page, where \"Suggest an assignee\" ranks the candidates by workload, overdue work, similar requests resolved and ratings. A person who is marked unavailable keeps the requests they already have. An Assignee cannot reassign a request but can ask for it with a reason: the Admins get an email and a bell line, the request shows under \"Reassign asked\" on All Requests, and an Admin either reassigns it or leaves it where it is and says why. Until then it stays with the Assignee and its clock keeps running. The Requester does not see any of this.",
            AdminLinks.Routing),
        new(
            "Service levels (SLA)",
            ["sla", "service level", "overdue", "at risk", "target", "late", "deadline"],
            "Every request has a resolution target that depends on its priority (the settings Sla.Critical.Minutes, Sla.High.Minutes, Sla.Medium.Minutes and Sla.Low.Minutes). The clock runs while a request is New or In Progress, stops while it is Blocked / Waiting and stops when it is Resolved. At risk means the percentage of the target set in Sla.AtRiskPercent is used (80 by default); Overdue means all of it is. A priority change keeps the time already used and works the dates out against the new target.",
            AdminLinks.Requests),
        new(
            "Approvals",
            ["approval", "approve", "approver", "reject", "manager", "vpn", "pending approvals"],
            "Sub-categories that need approval (such as VPN Access and Account & Access) wait for it before any work starts: the request is held with no Assignee and a stopped clock, and the Requester's reporting manager (or an Admin when there is none) is emailed and decides on the Pending Approvals screen or on the request page. Approving starts the work and assigns an available Assignee. Rejecting needs a reason, closes the request and cannot be undone. An Assignee can also hold a request for an Admin's approval, and approving resumes it with the same Assignee. An approval nobody has decided after 2 working days gets one reminder email and a \"Waiting too long\" flag.",
            AdminLinks.Approvals),
        new(
            "Reminders",
            ["remind", "reminder", "nudge", "waiting for reply", "unanswered", "warning", "warn"],
            "A background job checks every 5 minutes. An Assignee gets one warning when a request of theirs becomes at risk and one when it becomes overdue, as an email and a bell line; a request on hold is not warned about while its clock is stopped, and a request handed over warns its new Assignee too. An approval undecided for 2 working days (Approval.ReminderAfterWorkingDays) gets one reminder email to the approver. A question that support asked the Requester (a hold with the reason Information) and that is still unanswered after 2 working days (Reply.ReminderAfterWorkingDays) gets one reminder to the Requester, as an email and a bell line. Working days are set in Calendar.WorkingDays (Monday to Friday by default). Each reminder goes out once.",
            null),
        new(
            "Users, sign-in and roles",
            ["user", "account", "password", "lock", "locked", "unlock", "deactivate", "role", "login", "sign in", "sign-in"],
            "Admins create users with a role (Requester, Assignee or Admin), department, reporting manager and a first password, edit them, deactivate or reactivate them, unlock a locked account and set a temporary password, all on the Users tab of System. A first or temporary password is only for the first sign-in: the person has to choose their own before they can do anything else, and the Users tab marks such accounts. Setting a password also signs the person out everywhere else, and anyone can change their own password from the account menu. Nobody is deleted: an inactive person cannot sign in and a live session ends at once, but their requests stay. An Admin cannot deactivate or demote themselves, and a person with open requests or an approval waiting for their decision cannot be deactivated or moved to another role. An account locks after 5 failed sign-ins (Auth.MaxFailedAccessAttempts) for 15 minutes (Auth.LockoutMinutes), and an Admin can unlock it earlier.",
            AdminLinks.Users),
        new(
            "The catalogue (sub-categories)",
            ["catalogue", "catalog", "sub-category", "subcategory", "category", "sub category", "default priority", "minimum priority", "outage"],
            "On the Sub-categories tab an Admin adds, edits and deactivates sub-categories: name, description, default and minimum priority (Critical is never a default), whether approval is needed, and the form rules (asset tag, device type, target system, VPN fields). An outage sub-category is locked to High and shows on the Operations Dashboard until its requests are resolved. A sub-category that requests use is never deleted, only deactivated. A new sub-category has no Assignees until they are linked on Assignee Routing.",
            AdminLinks.Catalogue),
        new(
            "The audit log",
            ["audit", "log", "history of changes", "who changed", "recent changes"],
            "The audit log lists every change an Admin made to an account or to the catalogue, and each time a person chose their own password (who, what, to whom, when, newest first) and can be filtered by area, action and dates and exported as CSV (the newest 5,000 at most). It is read-only, never holds a password and is for Admins only.",
            AdminLinks.Audit),
        new(
            "Reports and the dashboard",
            ["dashboard", "report", "trend", "volume", "satisfaction", "rating", "average", "resolve time", "csat"],
            "The Operations Dashboard shows the situation now (open outages, open, unassigned, overdue, at risk, on hold, reopened and resolved counts, the workload per Assignee, and VPN access that ends soon) and Trends over 7, 30 or 90 days (raised and resolved, the share resolved within target, the average time to resolve and the Requesters' satisfaction, each beside the period just before). Once a request is resolved the Requester can rate it 1 to 5; reopening clears the rating.",
            AdminLinks.Dashboard),
        new(
            "Settings",
            ["setting", "settings", "configure", "configuration", "switch", "turn off", "turn on", "enable", "disable"],
            "Settings (service level targets, reminder delays, working days, lockout, upload limits and the AI switches) live in the database and are read when the API starts. There is no screen for them. The AI switches are Ai.IntakeEnabled, Ai.AssigneeSuggestionEnabled, Ai.WorkbenchEnabled, Ai.DigestEnabled, Ai.AssistantEnabled, Ai.RequesterAssistantEnabled and Ai.AdminAssistantEnabled; a feature that is off has no entry point on screen.",
            null),
        new(
            "Notifications and emails",
            ["email", "mail", "notification", "bell", "notify"],
            "Emails go out for a new request, an assignment, every status change, a resolution, a reopen, an approval asked and decided, reminders, service level warnings to the Assignee, and to the Admins when no Assignee is available. When support asks the Requester a question the Requester gets \"Support needs your reply\" instead of a routine status change. Every email also leaves a line in the bell, and so does every comment; an internal note tells only the Assignee. The person who did the action is not told about it. Mail is sent in the background, so a mail problem never breaks the action.",
            null),
        new(
            "AI help",
            ["ai", "assistant", "digest", "suggest", "suggestion", "model", "gemini"],
            "AI help is advice only and always has a rule-based fallback. Requesters have an intake chat and an assistant for their own requests, Assignees have a queue assistant, reply drafts, conversation catch-ups and priority suggestions, Admins have the assignee suggestion, the daily digest and this assistant. Nothing the AI writes is acted on without a person: no AI action changes a request, a user or a setting. The model never sees a real name, address or reference.",
            AdminLinks.Dashboard),
    ];

    /// <summary>The whole guide as one block of text for a model.</summary>
    public static string Text => string.Join('\n', Topics.Select(topic => $"- {topic.Title}: {topic.Text}"));

    /// <summary>The topic whose words appear in the question, or null. The one with the most matching words wins.</summary>
    public static Topic? Find(string question)
    {
        var text = question.ToLowerInvariant();
        return Topics
            .Select(topic => (Topic: topic, Hits: topic.Words.Count(word => text.Contains(word, StringComparison.Ordinal))))
            .Where(item => item.Hits > 0)
            .OrderByDescending(item => item.Hits)
            .Select(item => item.Topic)
            .FirstOrDefault();
    }
}
