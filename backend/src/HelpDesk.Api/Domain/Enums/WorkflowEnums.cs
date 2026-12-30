namespace HelpDesk.Api.Domain.Enums;

/// <summary>Where a request stands against its SLA target (US-14.4).</summary>
public enum SlaState
{
    OnTrack,
    AtRisk,
    Overdue,

    /// <summary>The clock is stopped while the request is Blocked / Waiting.</summary>
    Paused,

    /// <summary>Resolved within the target.</summary>
    Met,

    /// <summary>Resolved after the target had passed.</summary>
    Breached,
}

/// <summary>What the signed-in user can do with a request right now. The screen shows only these.</summary>
public enum RequestAction
{
    Start,
    Hold,
    Resume,
    Resolve,
    Reopen,
    ChangePriority,
    AddInternalNote,

    /// <summary>An Admin can assign or reassign the request (US-8.4).</summary>
    Assign,

    /// <summary>The viewer is the approver (or an Admin) and the request waits for their decision (US-9.2).</summary>
    Approve,

    Reject,

    /// <summary>Write a public reply: the requester and support staff, not an approver reading someone else's request.</summary>
    Comment,

    /// <summary>Add files: the requester on their own open request, the Assignee on theirs, an Admin on any open request (US-12.1).</summary>
    Attach,

    /// <summary>The Requester can rate how the resolution went, once their request is resolved by support.</summary>
    Rate,

    /// <summary>The Assignee asks the Admins to give the request to someone else.</summary>
    AskReassign,

    /// <summary>The Assignee takes that question back.</summary>
    WithdrawReassignAsk,

    /// <summary>An Admin leaves the request with its Assignee. Saying yes is <see cref="Assign"/>.</summary>
    DeclineReassignAsk,
}

/// <summary>How an Assignee's "ask to reassign" ended. Stored, so the numbers must not change.</summary>
public enum ReassignAskOutcome : byte
{
    Pending = 0,

    /// <summary>An Admin gave the request to someone else.</summary>
    Reassigned = 1,

    /// <summary>An Admin left it where it was.</summary>
    Declined = 2,

    /// <summary>The Assignee took it back.</summary>
    Withdrawn = 3,

    /// <summary>The request was closed before anyone decided.</summary>
    RequestClosed = 4,
}

/// <summary>What an Assignee is warned about. Stored, so the numbers must not change.</summary>
public enum SlaWarningKind : byte
{
    /// <summary>Most of the target time is used and the request is not overdue yet.</summary>
    AtRisk = 1,

    /// <summary>The target has passed.</summary>
    Overdue = 2,
}
