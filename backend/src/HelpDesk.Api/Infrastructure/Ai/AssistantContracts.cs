using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// One message of a conversation as the assistant sees it. When is the local date and time the Assignee reads; the text is already
/// redacted. IsNew is true when someone else wrote it after the Assignee last wrote on that request, so it has not been answered.
/// </summary>
public sealed record AssistantNote(ThreadVoice Voice, string When, string Text, bool IsNew);

/// <summary>
/// A request as the assistant sees it. Handle is the token the model uses for it, such as <c>[REQ_3]</c>: the real reference is never
/// sent to a model, and the code puts it back afterwards. The text fields are redacted. Everything else was worked out by the code,
/// so the model never has to count, compare dates or decide what is overdue.
/// </summary>
public sealed record AssistantTicket(
    string Handle,
    string Title,
    string Requester,
    string SubCategory,
    Priority Priority,
    string Status,
    SlaState Sla,
    string DueText,
    int? MinutesToDue,
    string Created,
    string? Assigned,
    string LastActivity,
    bool AssignedToday,
    bool WaitingForMyReply,
    bool IsOutage,
    int Reopened,
    string? WaitingOn,
    int Rank,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<AssistantNote> Notes,
    string? Resolved = null,
    string? Outcome = null,
    int? Rating = null,
    string? Feedback = null)
{
    public bool IsOpen => Resolved is null;
}

/// <summary>The numbers of the queue, counted by the code. The model is told to use these and never to count for itself.</summary>
public sealed record AssistantCounts(
    int Open,
    int New,
    int InProgress,
    int WaitingForApproval,
    int OtherHolds,
    int Overdue,
    int AtRisk,
    int WaitingForMyReply,
    int AssignedToday,
    int NewMessagesToday);

/// <summary>Everything the assistant may talk about: the Assignee's own open requests (most pressing first) and the ones they resolved lately.</summary>
public sealed record AssistantWorkspace(
    string Now,
    string Today,
    string TimeNote,
    AssistantCounts Counts,
    IReadOnlyList<AssistantTicket> Open,
    int OpenNotShown,
    IReadOnlyList<AssistantTicket> Resolved,
    int ResolvedDays,
    IReadOnlyList<string> SlaTargets);

/// <summary>More of one request, asked for by the model in a second round: its whole conversation and what happened to it.</summary>
public sealed record AssistantThread(string Handle, IReadOnlyList<AssistantNote> Notes, IReadOnlyList<string> Events);

/// <summary>One message of the chat. The text of the Assignee's messages is redacted; an assistant message is data like any other.</summary>
public sealed record AssistantMessage(bool FromUser, string Text);

/// <summary>
/// The chat so far, the workspace and, in a second round, the extra detail the model asked for. In the last round the model must
/// answer, because the code never lets it ask more than once.
/// </summary>
public sealed record AssistantRequest(
    IReadOnlyList<AssistantMessage> Messages,
    AssistantWorkspace Workspace,
    IReadOnlyList<AssistantThread> Threads,
    bool IsLastRound);

/// <summary>
/// What a provider makes of a question. OnTopic is false for anything that is not about the help desk, and then the answer is not used.
/// With no answer the model asks for more: the conversations of up to three requests, or the requests resolved in the last days.
/// References are the requests the answer is about, in the order they matter, and become cards under the answer.
/// SuggestNewRequest is only used for a Requester: the person wants something that is not one of their requests yet, such as help with a
/// fault or access to a system, and the answer gets a button to the page where a new request is raised.
/// </summary>
public sealed record AssistantTurn(
    bool OnTopic,
    string? Answer,
    IReadOnlyList<string> References,
    IReadOnlyList<string> NeedThreads,
    int? NeedResolvedDays,
    bool SuggestNewRequest = false);
