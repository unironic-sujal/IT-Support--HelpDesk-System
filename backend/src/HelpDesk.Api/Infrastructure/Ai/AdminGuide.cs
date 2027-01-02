using System.Text.RegularExpressions;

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
            ["status", "hold", "blocked", "waiting", "resume", "reopen", "resolve", "replied", "answered"],
            "A request is New (assigned, not started), In Progress, Blocked / Waiting or Resolved. Blocked / Waiting always has a reason: Approval (an approver decides, and the request carries on by itself afterwards), Information (support asked the Requester a question) or Third party. When the Requester answers, the request does not move by itself: it is marked \"Requester replied\" in its Assignee's queue, and the Assignee resumes it. An Admin finds these requests under \"Requester replied\" on All Requests, a tab that is there while there are any. A blocked request cannot go straight to Resolved: it is resumed to In Progress first. A resolved request can be reopened with a reason by its Requester or an Admin, except one closed because its approval was rejected. The words that go with a hold, a resolution, an approval, a rejection or a reopening show in the conversation as part of that change.",
            AdminLinks.Requests),
        new(
            "How a request gets its Assignee",
            ["assign", "assigned", "who gets", "auto", "automatic", "least busy", "reassign", "routing", "route", "unavailable", "available", "availability", "nobody", "hand over"],
            "A new request goes automatically to the available Assignee who is linked to its sub-category and has the fewest open requests; a tie goes to the Assignee who was given a request least recently. If nobody is available, the request stays New and unassigned and the Admins are emailed. On Assignee Routing an Admin marks someone available or unavailable with the menu in their row, which saves at once, and chooses the sub-categories they handle with Edit. Admins assign or reassign from the request page, where \"Suggest an assignee\" ranks the candidates by workload, overdue work, similar requests resolved and ratings. A person who is marked unavailable keeps the requests they already have, and sees on their own queue whether new ones come to them. An Assignee cannot reassign a request but can ask for it with a reason: the Admins get an email and a bell line, the request shows under \"Reassign asked\" on All Requests, and an Admin either reassigns it or leaves it where it is and says why. Until then it stays with the Assignee and its clock keeps running. The Requester does not see any of this.",
            AdminLinks.Routing),
        new(
            "Service levels (SLA)",
            ["sla", "service level", "overdue", "at risk", "target", "late", "deadline"],
            "Every request has a resolution target that depends on its priority (the settings Sla.Critical.Minutes, Sla.High.Minutes, Sla.Medium.Minutes and Sla.Low.Minutes). The clock runs while a request is New or In Progress, stops while it is Blocked / Waiting (also while an answer from the Requester waits to be read) and stops when it is Resolved. At risk means the percentage of the target set in Sla.AtRiskPercent is used (80 by default); Overdue means all of it is. A priority change keeps the time already used and works the dates out against the new target.",
            AdminLinks.Requests),
        new(
            "Approvals",
            ["approval", "approve", "approver", "reject", "manager", "vpn", "pending approvals"],
            "Sub-categories that need approval (such as VPN Access and Account & Access) wait for it before any work starts: the request is held with no Assignee and a stopped clock, and the Requester's reporting manager (or an Admin when there is none) is emailed and decides on the Pending Approvals screen or on the request page. Approving can carry a note, starts the work and assigns an available Assignee. Rejecting needs a reason, closes the request and cannot be undone. An Assignee can also hold a request for an Admin's approval and say why it is needed, and approving resumes it with the same Assignee. An approval nobody has decided after 2 working days gets one reminder email and a \"Waiting too long\" flag.",
            AdminLinks.Approvals),
        new(
            "Reminders",
            ["remind", "reminder", "nudge", "waiting for reply", "unanswered", "warning", "warn"],
            "A background job checks every 5 minutes. An Assignee gets one warning when a request of theirs becomes at risk and one when it becomes overdue, as an email and a bell line; a request on hold is not warned about while its clock is stopped, and a request handed over warns its new Assignee too. An approval undecided for 2 working days (Approval.ReminderAfterWorkingDays) gets one reminder email to the approver. A question that support asked the Requester (a hold with the reason Information) and that is still unanswered after 2 working days (Reply.ReminderAfterWorkingDays) gets one reminder to the Requester, as an email and a bell line. Working days are set in Calendar.WorkingDays (Monday to Friday by default). Each reminder goes out once.",
            null),
        new(
            "Users, sign-in and roles",
            ["user", "account", "lock", "locked", "unlock", "deactivate", "delete", "role", "department", "login", "sign in", "sign-in"],
            "Admins create users with a role (Requester, Assignee or Admin), department, reporting manager and a first password, edit them, deactivate or reactivate them, unlock a locked account and set a temporary password, all on the Users tab of System. Nobody is deleted: an inactive person cannot sign in and a live session ends at once, but their requests stay. An Admin cannot deactivate or demote themselves, and a person with open requests or an approval waiting for their decision cannot be deactivated or moved to another role. An account locks after 5 failed sign-ins (Auth.MaxFailedAccessAttempts) for 15 minutes (Auth.LockoutMinutes). The sign-in page does not say that an account is locked; its owner gets an email about it. The lock ends by itself, when the owner resets the password with \"Forgot your password?\", or when an Admin unlocks the account.",
            AdminLinks.Users),
        new(
            "Passwords",
            ["password", "forgot", "forgotten", "reset", "reset link", "temporary password", "change password"],
            "Somebody who has forgotten their password uses \"Forgot your password?\" on the sign-in page: they type their email and, when an active account uses it, get a link that works once, for 30 minutes. Choosing a new password with it also unlocks the account and signs the person out everywhere else. When they cannot read that mailbox, an Admin sets a temporary password on the Users tab of System. A first or temporary password is only for the first sign-in: the person has to choose their own before they can do anything else, and the Users tab marks such accounts. Anyone who is signed in changes their own password with the key button in the top bar. Nobody, an Admin included, can see a password.",
            AdminLinks.Users),
        new(
            "The catalogue (sub-categories)",
            ["catalogue", "catalog", "sub-category", "subcategory", "category", "sub category", "default priority", "minimum priority", "outage"],
            "On the Sub-categories tab an Admin adds, edits and deactivates sub-categories: name, description, default and minimum priority (Critical is never a default), whether approval is needed, and the form rules (asset tag, device type, target system, VPN fields). An outage sub-category is locked to High and shows on the Operations Dashboard until its requests are resolved. A sub-category that requests use is never deleted, only deactivated. A new sub-category has no Assignees until they are linked on Assignee Routing.",
            AdminLinks.Catalogue),
        new(
            "The audit log",
            ["audit", "log", "history of changes", "who changed", "recent changes"],
            "The audit log lists every change an Admin made to an account or to the catalogue, and each time a person chose their own password or used a reset link (who, what, to whom, when, newest first) and can be filtered by area, action and dates and exported as CSV (the newest 5,000 at most). It is read-only, never holds a password and is for Admins only.",
            AdminLinks.Audit),
        new(
            "The sign-in history",
            ["sign-in history", "signed in", "sign-ins", "sign ins", "logged in", "logins", "login history", "failed sign", "failed login", "ip address", "guessing", "last login"],
            "The Sign-in history tab of System lists every attempt to sign in, newest first: when, the person and the address that was typed, how it ended (signed in, wrong password, the wrong password that locked the account, refused while locked, no such account or an inactive account), the IP address and the browser. It can be searched by name, email or IP address, filtered by result and dates and exported as CSV (the newest 5,000 at most). Attempts stopped by the limit of sign-ins per minute are not in it. Lines are deleted after 90 days, a password is never kept, and only Admins see it. This assistant cannot read it: open the tab to see who signed in.",
            AdminLinks.SignIns),
        new(
            "The dashboard: right now",
            ["dashboard", "right now", "workload", "vpn access ending", "counts"],
            "The Operations Dashboard has two tabs. \"Right now\" shows the situation at this moment: open outages, open, unassigned, overdue, at risk, on hold, reopened and resolved counts, approvals waiting too long and Assignees who ask to hand a request over (each count opens its list), the workload per Assignee, and VPN access that ends soon. \"Trends\" shows how things moved over days.",
            AdminLinks.Dashboard),
        new(
            "The dashboard: trends, ratings and the digest",
            ["trend", "report", "volume", "satisfaction", "rating", "average", "resolve time", "csat", "digest", "chart"],
            "The Trends tab of the Operations Dashboard covers 7, 30 or 90 days, or two dates: requests raised and resolved, the share resolved within target, the average time to resolve and the Requesters' satisfaction, each beside the period just before, a chart per day or week and a bar per sub-category. Under them are the Digest, a short written reading of the last 7 or 30 days made when the Admin asks for it, and how much the AI help was used. Once a request is resolved the Requester can rate it 1 to 5 with a comment; reopening clears the rating.",
            AdminLinks.Trends),
        new(
            "Files on a request",
            ["file", "attach", "attachment", "upload", "screenshot"],
            "Files can be added on the request form and later on the request page: up to 5 for each request and 5 MB each, PNG, JPG, JPEG, PDF, TXT or LOG (the settings Upload.MaxFilesPerRequest, Upload.MaxFileSizeBytes and Upload.AllowedExtensions). The person who added a file can remove it until the request is resolved, and an Admin can remove any file at any time, so a picture that shows a password can always be taken out. Removing deletes the file for good; the request history keeps a line of who removed it.",
            null),
        new(
            "When two people change the same thing",
            ["at the same time", "same time", "someone else changed", "changed by someone else", "conflict", "reload"],
            "When two people change the same request, routing or account at the same moment, the first change is saved and the second person sees that it was changed by someone else and is asked to reload. Nothing is overwritten: reload, look at what changed, and do it again if it is still needed.",
            null),
        new(
            "Light and dark mode",
            ["dark", "light mode", "theme", "appearance"],
            "The sun and moon switch in the top bar turns dark mode on and off. Each person chooses for themselves, and the browser remembers it.",
            null),
        new(
            "Settings",
            ["setting", "settings", "configure", "configuration", "switch", "turn off", "turn on", "enable", "disable"],
            "Settings (service level targets, reminder delays, working days, lockout, upload limits and the AI switches) live in the database and are read when the API starts. There is no screen for them. The AI switches are Ai.IntakeEnabled, Ai.AssigneeSuggestionEnabled, Ai.WorkbenchEnabled, Ai.DigestEnabled, Ai.AssistantEnabled, Ai.RequesterAssistantEnabled and Ai.AdminAssistantEnabled; a feature that is off has no entry point on screen.",
            null),
        new(
            "Notifications and emails",
            ["email", "mail", "notification", "bell", "notify"],
            "Emails go out for a new request, an assignment, every status change, a resolution, a reopen, an approval asked and decided, reminders, service level warnings to the Assignee, an ask to reassign (to the Admins) and what came of it (to the Assignee), and to the Admins when no Assignee is available. When support asks the Requester a question the Requester gets \"Support needs your reply\" instead of a routine status change. Every email about a request also leaves a line in the bell, and so does every comment; an internal note tells only the Assignee. The person who did the action is not told about it. Mail is sent in the background, so a mail problem never breaks the action.",
            null),
        new(
            "AI help",
            ["ai", "assistant", "suggest", "suggestion", "model", "gemini", "catch me up", "draft"],
            "AI help is advice only and always has a rule-based fallback. Requesters have an intake chat and an assistant for their own requests, Assignees have a queue assistant, reply drafts, conversation catch-ups and priority suggestions, Admins have those same helps on a request, the assignee suggestion, the digest and this assistant. Nothing the AI writes is acted on without a person: no AI action changes a request, a user or a setting. The model never sees a real name, address or reference.",
            AdminLinks.Trends),
    ];

    /// <summary>The whole guide as one block of text for a model.</summary>
    public static string Text => string.Join('\n', Topics.Select(topic => $"- {topic.Title}: {topic.Text}"));

    /// <summary>
    /// The topic whose words appear in the question, or null. The one with the most matching words wins. A word counts where a word of the
    /// question starts with it, so "lock" is not found in "clock"; a word of up to three letters has to be the whole word ("ai", "log").
    /// </summary>
    public static Topic? Find(string question)
    {
        var text = question.ToLowerInvariant();
        return Topics
            .Select(topic => (Topic: topic, Hits: topic.Words.Count(word => Mentions(text, word))))
            .Where(item => item.Hits > 0)
            .OrderByDescending(item => item.Hits)
            .Select(item => item.Topic)
            .FirstOrDefault();
    }

    /// <summary>True when a word of the text starts with this one, or is this one when it is short.</summary>
    internal static bool Mentions(string text, string word) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}{(word.Length <= 3 ? "(?![\\p{L}\\p{N}])" : string.Empty)}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}
