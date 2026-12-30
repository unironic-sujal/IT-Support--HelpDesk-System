namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// How the help desk works, in fixed words, for the basic assistant of a Requester. It answers only when the question is clearly about how
/// something is done here, so a fault ("I cannot open the file") or a question about a request ("was it reopened") goes on to the other
/// rules. Every sentence describes what the screens and the rules do.
/// </summary>
internal static class RequesterHowTo
{
    public const string ForgottenPassword =
        "If it is the password of this help desk that you forgot, no request is needed: open the sign-in page and choose \"Forgot your password?\". A link that works once, for 30 minutes, arrives by email.";

    private const string ChangePassword =
        "Use the key button at the top of the page: it asks for your current password and the new one. " + ForgottenPassword;

    private const string RemoveFile =
        "Open the request and use the bin next to the file under Attachments. You can remove a file you added yourself, until the request is resolved. After that, or for a file somebody else added, ask an Admin.";

    private const string AddFile =
        "Open the request and add the file under Attachments, until the request is resolved. The page shows how many files, how large and which types are allowed. For a new request, you add files in the form before you send it.";

    private const string Reopen =
        "Open the resolved request and choose to reopen it, with a reason that says what is still wrong. There is no time limit. Work starts again, and a rating you gave is removed so you can rate the new result. A request that was closed because its approval was rejected cannot be reopened: raise a new one.";

    private const string Rate =
        "Open the resolved request: you can give 1 to 5 stars and a comment there, and change them while the request stays resolved. A request that was closed because its approval was rejected is not rated.";

    private const string Cancel =
        "There is no button to cancel a request. Write a comment on it that says you do not need it any more, and support will close it.";

    private const string Priority =
        "The priority comes from the kind of request, and only support can change it. If it became more urgent, write a comment on the request that says why, for example that your work is blocked or that a deadline is near.";

    private const string Reply =
        "Open the request and write in the conversation. When support is waiting for your information, your reply is all that is needed: support reads it and carries on.";

    private const string Notifications =
        "You get an email and a line under the bell at the top of the page when your request is received, assigned, put on hold, approved or rejected, resolved or reopened. A comment from support shows under the bell only. If support waits a few working days for your answer, you get one reminder.";

    private const string Approvals =
        "Some kinds of request, such as VPN access, are approved by your reporting manager first, or by an Admin when you have none. Support starts after the approval and the time target does not run while it waits. When it is rejected the request is closed, and the reason is in the conversation.";

    private const string Statuses =
        "New: support has the request but has not started. In Progress: somebody is working on it. Waiting for Approval: an approver decides first. Blocked / Waiting: support waits for your answer or for somebody else, and the time target is paused. Resolved: the work is done, and you can rate it or reopen it.";

    private const string WhoSees =
        "You, the Assignee who handles your request, the Admins and, when it needs an approval, the approver can open your request and its files. Other Requesters cannot.";

    private static readonly string[] Asking =
    [
        "how do", "how can", "how to", "how does", "can i", "could i", "may i", "am i able", "is it possible", "is there a way", "where do", "where can", "i want to", "i would like to", "i'd like to",
    ];

    /// <summary>The answer, or null when the question is not about how something works.</summary>
    public static string? Answer(string question)
    {
        var text = question.ToLowerInvariant();

        bool Mentions(params string[] words) => words.Any(text.Contains);

        var asks = Mentions(Asking);

        if (Mentions("change my password", "change password", "change the password", "update my password") && !IsForgottenPassword(text))
        {
            return ChangePassword;
        }

        if (Mentions("attach", "upload", "screenshot", "a file", "my file", "the file", "files", "a photo", "a document"))
        {
            if (Mentions("remove", "delete", "take out", "wrong file"))
            {
                return RemoveFile;
            }

            if (asks && Mentions("attach", "upload", "add ", "send ", "screenshot"))
            {
                return AddFile;
            }
        }

        if (Mentions("not fixed", "isn't fixed", "isnt fixed") || (asks && Mentions("reopen", "re-open", "open it again")))
        {
            return Reopen;
        }

        if (asks && (Mentions("rate ", "my rating", "a rating", "give feedback") || text.TrimEnd('?', '.', ' ').EndsWith("rate", StringComparison.Ordinal)))
        {
            return Rate;
        }

        if (Mentions("cancel my", "cancel a request", "cancel the request", "cancel it", "cancel [req", "cancel this", "withdraw", "delete my request", "delete a request", "delete the request"))
        {
            return Cancel;
        }

        if (Mentions("priority") && (asks || Mentions("raise", "change", "increase", "who decides", "who sets")))
        {
            return Priority;
        }

        if (asks && Mentions("reply to", "answer support", "write to support", "add a comment", "contact support", "respond to"))
        {
            return Reply;
        }

        if (!Mentions("outlook", "teams", "not working") && Mentions("notification", "be notified", "get notified", "reminder", "get an email", "get emails", "send me an email", "will i know", "be told", "let me know when"))
        {
            return Notifications;
        }

        if (Mentions("who approves", "who has to approve", "who will approve", "how do approvals", "how does approval", "how does an approval", "how does the approval", "why does it need an approval", "need an approval first"))
        {
            return Approvals;
        }

        if (Mentions(" mean") && Mentions("what do", "what is", "what's", "meaning") && Mentions("status", "blocked", "on hold", "in progress", "waiting for approval", "resolved", "new"))
        {
            return Statuses;
        }

        return Mentions("who can see", "who sees", "can others see", "can other people see", "is it private", "are my requests private") ? WhoSees : null;
    }

    /// <summary>The person forgot a password or is locked out of an account. For the password of this help desk no request is needed.</summary>
    public static bool IsForgottenPassword(string question)
    {
        var text = question.ToLowerInvariant();

        bool Mentions(params string[] words) => words.Any(text.Contains);

        return (text.Contains("password", StringComparison.Ordinal) && Mentions("forgot", "forget", "reset", "lost", "don't remember", "dont remember", "do not remember", "can't remember", "cannot remember"))
            || Mentions("locked out", "account is locked", "unlock my account");
    }
}
