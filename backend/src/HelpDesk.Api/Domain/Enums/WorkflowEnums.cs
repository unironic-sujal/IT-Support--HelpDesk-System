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
}
