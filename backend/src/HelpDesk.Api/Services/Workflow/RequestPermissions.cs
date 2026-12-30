using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Services.Workflow;

/// <summary>The fields of a request that decide who may do what with it.</summary>
public readonly record struct RequestState(
    RequestStatus Status,
    HoldReason? HoldReason,
    ResolutionType? ResolutionType,
    int RequesterId,
    int? AssigneeId,
    Priority Priority,
    bool IsApprover = false,
    bool CanDecide = false,
    bool ReassignAsked = false);

/// <summary>Visibility (404 outside it) and the actions a user may take inside it (permission matrix 4.4).</summary>
public static class RequestPermissions
{
    /// <param name="isApprover">The user is the approver recorded on one of the request's approvals. An approver can see the request they decide, whatever their role (US-9.2).</param>
    public static bool CanView(int requesterId, int? assigneeId, int userId, string role, bool isApprover = false) => role switch
    {
        Roles.Admin => true,
        Roles.Requester => requesterId == userId || isApprover,
        Roles.Assignee => assigneeId == userId || isApprover,
        _ => false,
    };

    /// <summary>Who may add files. A resolved request is closed to new files. An approver reading someone else's request cannot.</summary>
    public static bool CanAttach(RequestStatus status, int requesterId, int? assigneeId, int userId, string role) =>
        status != RequestStatus.Resolved
        && role switch
        {
            Roles.Admin => true,
            Roles.Assignee => assigneeId == userId || requesterId == userId,
            Roles.Requester => requesterId == userId,
            _ => false,
        };

    /// <summary>
    /// Who may remove a file: whoever added it, until the request is resolved, and an Admin at any time, so a file that should never have been
    /// uploaded (a screenshot showing a password) can always be taken out. The caller has already checked that the user can open the request.
    /// </summary>
    public static bool CanRemoveAttachment(RequestStatus status, int uploadedById, int userId, string role) =>
        role == Roles.Admin || (uploadedById == userId && status != RequestStatus.Resolved);

    public static TransitionActor ActorFor(string role) => role switch
    {
        Roles.Admin => TransitionActor.Admin,
        Roles.Assignee => TransitionActor.Assignee,
        Roles.Requester => TransitionActor.Requester,
        _ => TransitionActor.None,
    };

    public static bool IsStaff(string role) => role is Roles.Assignee or Roles.Admin;

    /// <summary>The actions this user can take now. Used by the screen, so it never offers one the server would refuse.</summary>
    public static IReadOnlyList<RequestAction> ActionsFor(RequestState state, int userId, string role)
    {
        if (!CanView(state.RequesterId, state.AssigneeId, userId, role, state.IsApprover))
        {
            return [];
        }

        var actor = ActorFor(role);
        var staff = IsStaff(role);
        var actions = new List<RequestAction>();

        if (staff
            && state.AssigneeId is not null
            && StatusTransitions.IsAllowed(state.Status, RequestStatus.InProgress, actor)
            && state.Status == RequestStatus.New)
        {
            actions.Add(RequestAction.Start);
        }

        if (staff && StatusTransitions.IsAllowed(state.Status, RequestStatus.BlockedWaitingForApproval, actor))
        {
            actions.Add(RequestAction.Hold);
        }

        if (staff
            && state.Status == RequestStatus.BlockedWaitingForApproval
            && StatusTransitions.IsAllowed(state.Status, RequestStatus.InProgress, actor, state.HoldReason))
        {
            actions.Add(RequestAction.Resume);
        }

        if (staff && StatusTransitions.IsAllowed(state.Status, RequestStatus.Resolved, actor))
        {
            actions.Add(RequestAction.Resolve);
        }

        // Only the requester reopens their own request. An approver who can read it is not the requester.
        var ownRequest = role != Roles.Requester || state.RequesterId == userId;
        if (state.Status == RequestStatus.Resolved
            && ownRequest
            && state.ResolutionType != ResolutionType.RejectedByApprover
            && StatusTransitions.IsAllowed(RequestStatus.Resolved, RequestStatus.InProgress, actor))
        {
            actions.Add(RequestAction.Reopen);
        }

        // The satisfaction question is the Requester's, and only for work that support finished (not a rejected approval).
        if (state.Status == RequestStatus.Resolved
            && state.ResolutionType == ResolutionType.Completed
            && role == Roles.Requester
            && state.RequesterId == userId)
        {
            actions.Add(RequestAction.Rate);
        }

        if (staff && state.Status != RequestStatus.Resolved)
        {
            actions.Add(RequestAction.ChangePriority);
        }

        if (staff)
        {
            actions.Add(RequestAction.AddInternalNote);
        }

        if (staff || state.RequesterId == userId)
        {
            actions.Add(RequestAction.Comment);
        }

        if (CanAttach(state.Status, state.RequesterId, state.AssigneeId, userId, role))
        {
            actions.Add(RequestAction.Attach);
        }

        if (state.CanDecide)
        {
            actions.Add(RequestAction.Approve);
            actions.Add(RequestAction.Reject);
        }

        if (role == Roles.Admin && state.Status != RequestStatus.Resolved)
        {
            actions.Add(RequestAction.Assign);

            if (state.ReassignAsked)
            {
                actions.Add(RequestAction.DeclineReassignAsk);
            }
        }

        // The Assignee cannot give the request away (US-8.4), only ask an Admin to.
        if (role == Roles.Assignee && state.AssigneeId == userId && state.Status != RequestStatus.Resolved)
        {
            actions.Add(state.ReassignAsked ? RequestAction.WithdrawReassignAsk : RequestAction.AskReassign);
        }

        return actions;
    }
}
