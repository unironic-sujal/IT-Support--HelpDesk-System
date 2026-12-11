using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Services.Workflow;

/// <summary>Who makes a status change. The System is the automation (approvals, assignment).</summary>
[Flags]
public enum TransitionActor
{
    None = 0,
    Requester = 1,
    Assignee = 2,
    Admin = 4,
    System = 8,
    Staff = Assignee | Admin,
}

/// <summary>The allowed status changes of section 4.1, in one table so every pair can be tested.</summary>
public static class StatusTransitions
{
    private sealed record Rule(RequestStatus From, RequestStatus To, TransitionActor Actors);

    private static readonly Rule[] Rules =
    [
        new(RequestStatus.New, RequestStatus.InProgress, TransitionActor.Staff | TransitionActor.System),
        new(RequestStatus.New, RequestStatus.BlockedWaitingForApproval, TransitionActor.System),
        new(RequestStatus.InProgress, RequestStatus.BlockedWaitingForApproval, TransitionActor.Staff),
        new(RequestStatus.BlockedWaitingForApproval, RequestStatus.InProgress, TransitionActor.Staff | TransitionActor.System),
        new(RequestStatus.BlockedWaitingForApproval, RequestStatus.New, TransitionActor.System),
        new(RequestStatus.BlockedWaitingForApproval, RequestStatus.Resolved, TransitionActor.System),
        new(RequestStatus.InProgress, RequestStatus.Resolved, TransitionActor.Staff),
        new(RequestStatus.Resolved, RequestStatus.InProgress, TransitionActor.Requester | TransitionActor.Admin),
    ];

    /// <param name="holdReason">The reason of the current hold. Staff can end only an Information or Third party hold.</param>
    public static bool IsAllowed(RequestStatus from, RequestStatus to, TransitionActor actor, HoldReason? holdReason = null)
    {
        var rule = Rules.FirstOrDefault(candidate => candidate.From == from && candidate.To == to);
        if (rule is null || (rule.Actors & actor) == 0)
        {
            return false;
        }

        // An approval hold ends when the approval is decided, not when someone chooses to resume.
        var staffResume = from == RequestStatus.BlockedWaitingForApproval
            && to == RequestStatus.InProgress
            && (actor & TransitionActor.Staff) != 0;

        return !staffResume || holdReason != HoldReason.Approval;
    }

    public static string Label(RequestStatus status, HoldReason? holdReason = null) => status switch
    {
        RequestStatus.New => "New",
        RequestStatus.InProgress => "In Progress",
        RequestStatus.Resolved => "Resolved",
        _ => holdReason == HoldReason.Approval ? "Waiting for Approval" : "Blocked / Waiting",
    };
}
