using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// A request as the Requester's assistant sees it. Handle is the token the model uses, such as <c>[REQ_3]</c>: a real reference is never
/// sent to a model. The text fields are redacted and the rest was worked out by the code. For a request the Requester has to decide as an
/// approver, AskedBy and Since say who asked and since when, and ToDecide holds
/// what the approver reads on the Pending Approvals page: the reason, the details and the note that came with the ask. Notes are public
/// messages only: an internal note is never loaded.
/// </summary>
public sealed record RequesterTicket(
    string Handle,
    string Title,
    string SubCategory,
    Priority Priority,
    string Status,
    SlaState Sla,
    string DueText,
    string Created,
    string LastActivity,
    string? Assignee,
    string? WaitingOn,
    bool NeedsMe,
    bool IsOutage,
    int Reopened,
    int Rank,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<AssistantNote> Notes,
    string? Resolved = null,
    string? Outcome = null,
    int? Rating = null,
    bool CanRate = false,
    string? AskedBy = null,
    string? Since = null,
    DecisionFacts? ToDecide = null)
{
    public bool IsOpen => Resolved is null && AskedBy is null;
}

/// <summary>
/// What an approver has in front of them when they decide, redacted. Facts are short lines worked out by the code ("VPN access from 2026-12-01
/// for 2 months"). Note is what the person who asked for the approval wrote to the approver.
/// </summary>
public sealed record DecisionFacts(string Reason, IReadOnlyList<string> Facts, string? Note);

/// <summary>The numbers of the Requester's requests, counted by the code. The model is told to use these and never to count for itself.</summary>
public sealed record RequesterCounts(
    int Open,
    int New,
    int InProgress,
    int WaitingForApproval,
    int WaitingForMe,
    int OtherHolds,
    int Overdue,
    int AtRisk,
    int NewReplies,
    int ToRate,
    int ToDecide,
    int Resolved,
    int Rated);

/// <summary>What one kind of request needs, so the assistant can say what to prepare and how long it takes. Worked out from the catalogue.</summary>
public sealed record RequesterCatalogueItem(string Name, string Description, Priority DefaultPriority, string Target, string Needs);

/// <summary>
/// Everything the Requester's assistant may talk about: their own open requests (the ones that need them first), the ones resolved lately,
/// the requests they have to approve as someone's manager, and the catalogue of what can be asked for.
/// </summary>
public sealed record RequesterWorkspace(
    string Now,
    string Today,
    string TimeNote,
    RequesterCounts Counts,
    IReadOnlyList<RequesterTicket> Open,
    int OpenNotShown,
    IReadOnlyList<RequesterTicket> Resolved,
    int ResolvedDays,
    IReadOnlyList<RequesterTicket> ToDecide,
    IReadOnlyList<RequesterCatalogueItem> Catalogue);

/// <summary>The chat so far, the workspace and, in a second round, the extra detail the model asked for.</summary>
public sealed record RequesterAssistRequest(
    IReadOnlyList<AssistantMessage> Messages,
    RequesterWorkspace Workspace,
    IReadOnlyList<AssistantThread> Threads,
    bool IsLastRound)
{
    public IEnumerable<RequesterTicket> Tickets => Workspace.Open.Concat(Workspace.Resolved).Concat(Workspace.ToDecide);
}
