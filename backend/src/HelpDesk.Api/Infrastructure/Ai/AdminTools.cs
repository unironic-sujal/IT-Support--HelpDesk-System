namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>One look the Admin's assistant may ask for: what it finds and which arguments it takes. Every argument is optional plain text.</summary>
public sealed record AdminToolSpec(string Name, string Finds, IReadOnlyDictionary<string, string> Args);

/// <summary>
/// The fixed list of looks the Admin's assistant has. They are the only way it learns more than the overview, they only read, and each
/// one is carried out by the code, which checks the arguments, limits the rows, removes names and addresses and works out every figure.
/// The model never touches the database.
/// </summary>
public static class AdminTools
{
    public const int MaxRounds = 5;
    public const int MaxLooksPerRound = 3;
    public const int MaxLooks = 8;
    public const int MaxArgumentLength = 100;

    private static AdminToolSpec Spec(string name, string finds, params (string Name, string Help)[] args) =>
        new(name, finds, args.ToDictionary(arg => arg.Name, arg => arg.Help, StringComparer.Ordinal));

    public static readonly IReadOnlyList<AdminToolSpec> Specs =
    [
        Spec(
            "requests",
            "Finds requests anywhere in the help desk and counts them. Gives the number of matches and up to 'limit' of them, each with its token, title, requester, assignee, sub-category, priority, status, service level and age, whether the Requester has answered a question that put it on hold, and the reason when its Assignee asks to hand it over.",
            ("status", "New, InProgress, OnHold, Resolved or Open (every status but Resolved)"),
            ("hold", "Approval, Information or ThirdParty: only requests on that kind of hold"),
            ("priority", "Critical, High, Medium or Low"),
            ("assignee", "a person token such as [NAME_2], or none for requests with no Assignee"),
            ("requester", "a person token such as [NAME_2]: only requests this person raised"),
            ("subCategory", "the name of a sub-category, as listed under Sub-categories"),
            ("reply", "Awaited: on hold until the Requester answers. Answered: the Requester has answered, but it is still on hold"),
            ("reassignAsked", "true: only requests whose Assignee asks for them to go to someone else"),
            ("sla", "Overdue or AtRisk (open requests only)"),
            ("olderThanDays", "only requests created more than this many days ago"),
            ("createdWithinDays", "only requests created in the last this many days"),
            ("resolvedWithinDays", "only requests resolved in the last this many days"),
            ("search", "words that appear in the title"),
            ("reopened", "true: only requests that were reopened"),
            ("sort", "urgent (default for open requests), oldest or newest"),
            ("limit", "how many to list, 1 to 25 (default 12)")),
        Spec(
            "request",
            "Everything about one request: its details, the conversation including internal notes, what happened to it, its approvals with why they were asked for, an open ask to hand it over, how many files it has and its rating.",
            ("request", "the request token, such as [REQ_3]")),
        Spec(
            "person",
            "One member of staff or one user in depth: role, availability, their open work by status, what they ask to hand over, the sub-categories they handle, how many they resolved lately, their ratings with the comments, and what they raised.",
            ("who", "a person token such as [NAME_2]")),
        Spec(
            "users",
            "Lists the user directory with counts: role, department, whether the account is active, available, locked or still on a password an Admin set, and the reporting manager.",
            ("role", "Requester, Assignee or Admin"),
            ("state", "active, inactive, locked, unavailable or temporaryPassword (has not chosen their own password yet)"),
            ("noManager", "true: only people with no reporting manager"),
            ("search", "words from a name, department or email"),
            ("limit", "how many to list, 1 to 25 (default 12)")),
        Spec(
            "routing",
            "Who handles which sub-category: the linked Assignees with their availability and open work, and the sub-categories where nobody is available.",
            ("subCategory", "the name of one sub-category (otherwise all of them)")),
        Spec(
            "catalogue",
            "The sub-category settings: default and minimum priority, approval, outage, form rules, whether it is active, and how many requests it had lately.",
            ("subCategory", "the name of one sub-category (otherwise all of them)")),
        Spec(
            "approvals",
            "The approvals waiting for a decision (who must decide, why it is needed, since when, whether they waited too long) or the ones decided lately with their reasons.",
            ("state", "pending (default) or decided"),
            ("days", "for decided approvals, how many days back, 1 to 90 (default 14)")),
        Spec(
            "report",
            "The figures of a stretch of days beside the stretch just before: raised, resolved, resolved within target, average time to resolve, reopened, satisfaction, and the busiest sub-categories and priorities.",
            ("days", "1 to 90 (default 7)")),
        Spec(
            "ratings",
            "What Requesters said after their request was resolved: the average, the average per sub-category, and the lowest scores with their comments.",
            ("days", "how many days back, 1 to 90 (default 30)"),
            ("assignee", "a person token such as [NAME_2]"),
            ("subCategory", "the name of one sub-category"),
            ("maxScore", "only scores up to this one, 1 to 5")),
        Spec(
            "audit",
            "The audit log: what Admins changed on accounts and the catalogue, and when people chose their own password or used a reset link, newest first.",
            ("days", "how many days back, 1 to 90 (default 7)"),
            ("action", "one audit action, such as PasswordSet (by an Admin), PasswordChanged (by the person), PasswordReset (with an emailed link) or UserDeactivated"),
            ("who", "a person token such as [NAME_2], matching the Admin who acted or the person it was done to"),
            ("limit", "how many to list, 1 to 30 (default 15)")),
        Spec(
            "settings",
            "The help desk settings and their values (service level targets, reminder delays, working days, lockout, upload limits, AI switches).",
            ("prefix", "the start of a setting name, such as Sla or Ai")),
    ];

    public static IReadOnlyList<string> Names { get; } = Specs.Select(spec => spec.Name).ToList();

    public static AdminToolSpec? Find(string name) => Specs.FirstOrDefault(spec => string.Equals(spec.Name, name, StringComparison.Ordinal));

    /// <summary>True when the call names a look that exists and uses only arguments that look has, each short enough.</summary>
    public static bool IsWellFormed(AdminToolCall call) =>
        Find(call.Name) is { } spec
        && call.Args.Count <= spec.Args.Count
        && call.Args.All(arg => spec.Args.ContainsKey(arg.Key) && arg.Value.Length is > 0 and <= MaxArgumentLength);
}
