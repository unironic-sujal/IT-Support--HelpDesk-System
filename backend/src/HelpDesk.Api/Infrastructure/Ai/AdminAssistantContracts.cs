namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The numbers of the whole help desk, counted by the code. The model is told to quote them and never to count for itself. A hold for
/// information is either waiting for the Requester or, once they have answered, for its Assignee (RequesterReplied): never both.
/// </summary>
public sealed record AdminCounts(
    int Open,
    int New,
    int InProgress,
    int WaitingForApproval,
    int WaitingForRequester,
    int OnThirdParty,
    int Unassigned,
    int Overdue,
    int AtRisk,
    int ApprovalsTooLong,
    int ReopenedOpen,
    int CreatedToday,
    int ResolvedToday,
    int CreatedLast7Days,
    int ResolvedLast7Days,
    int ReassignAsked = 0,
    int RequesterReplied = 0);

/// <summary>
/// One member of staff (an Assignee or an Admin) as the assistant sees them. Who is a placeholder such as <c>[NAME_2]</c>, never a real
/// name: the code puts the real name back into the answer.
/// </summary>
public sealed record AdminStaffFacts(
    string Who,
    string Role,
    bool Active,
    bool Available,
    int Open,
    int Overdue,
    int AtRisk,
    int WaitingForRequester,
    int ResolvedLast30Days,
    double? AverageRatingLast30Days,
    int RatingsLast30Days,
    int SubCategories,
    int RequesterReplied = 0);

/// <summary>A sub-category and who can take its requests. A gap is a sub-category with open requests and nobody available to take them.</summary>
public sealed record AdminGapFacts(string SubCategory, int Open, int Unassigned, int LinkedAssignees, int AvailableAssignees);

/// <summary>
/// Something worth the Admin's attention, found by fixed rules and worded by the code. Severity is "high", "medium" or "info". The
/// link says where to go to look at it.
/// </summary>
public sealed record AdminAttentionItem(string Severity, string Text, AdminLink? Link);

/// <summary>
/// Where an answer sends the Admin. Screen is one of <see cref="AdminLinks.Screens"/>; Request is the token of one request (screen
/// "request" only); Filters hold what narrows the screen, such as <c>view=Overdue</c> or <c>assignee=[NAME_2]</c>. The model only ever
/// picks values from fixed lists, and the code builds the real address.
/// </summary>
public sealed record AdminLink(string Screen, string? Request, IReadOnlyDictionary<string, string> Filters);

/// <summary>Everything the assistant always knows: the numbers, the staff, the routing gaps and what needs attention.</summary>
public sealed record AdminOverview(
    string Now,
    string Today,
    string TimeNote,
    AdminCounts Counts,
    IReadOnlyList<AdminStaffFacts> Staff,
    IReadOnlyList<AdminGapFacts> Gaps,
    IReadOnlyList<AdminAttentionItem> Attention,
    IReadOnlyList<string> SlaTargets,
    IReadOnlyList<string> SubCategories);

/// <summary>A look the model asks for. Name is one of <see cref="AdminTools.Names"/>; the arguments are plain text the code validates.</summary>
public sealed record AdminToolCall(string Name, IReadOnlyDictionary<string, string> Args);

/// <summary>What a look found, written by the code from the database and already redacted. Asked says what was looked up.</summary>
public sealed record AdminToolResult(string Name, string Asked, IReadOnlyList<string> Lines);

/// <summary>
/// The chat so far, the overview and what the earlier rounds found. Round counts from 1. In the last round the model must answer,
/// because the code never lets it look more than a few times.
/// </summary>
public sealed record AdminAssistRequest(
    IReadOnlyList<AssistantMessage> Messages,
    AdminOverview Overview,
    IReadOnlyList<AdminToolResult> Results,
    int Round,
    int MaxRounds)
{
    public bool IsLastRound => Round >= MaxRounds;
}

/// <summary>
/// What a provider makes of a question. OnTopic is false for anything that is not about the help desk. With no answer the model asks to
/// look at more (Tools). References are the requests the answer is about, in the order they matter, and become cards under the answer;
/// Links are the screens worth opening.
/// </summary>
public sealed record AdminTurn(
    bool OnTopic,
    string? Answer,
    IReadOnlyList<string> References,
    IReadOnlyList<AdminLink> Links,
    IReadOnlyList<AdminToolCall> Tools);
