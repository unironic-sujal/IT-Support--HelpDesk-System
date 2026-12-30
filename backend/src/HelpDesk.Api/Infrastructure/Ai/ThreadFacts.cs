namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>Where a request stands in its conversation. Worked out by the code from the status, the hold and who wrote last.</summary>
public enum ThreadMoment
{
    /// <summary>New, and nobody has started on it.</summary>
    NotStarted,

    /// <summary>In progress, with nothing from the Requester that still needs a reply.</summary>
    InProgress,

    /// <summary>The Requester wrote last and nobody has replied.</summary>
    RequesterWrote,

    /// <summary>Reopened, and nobody has replied to the reason.</summary>
    Reopened,

    /// <summary>On hold: support asked for information and has no answer yet.</summary>
    AskedForInformation,

    /// <summary>On hold for information, and the Requester has answered.</summary>
    Answered,

    WaitingForApproval,

    WaitingForThirdParty,

    Resolved,

    /// <summary>The Requester wrote after it was resolved.</summary>
    WroteAfterResolved,

    /// <summary>Closed because the approval was rejected. It cannot be reopened.</summary>
    ClosedByRejection,
}

/// <summary>
/// What the code knows about a request that its conversation does not say. A model is told these and never has to work them out.
/// WaitingOn says whose turn it is, such as "support (the requester has answered)". ReassignReason is the reason of an ask to give the
/// request to someone else that no Admin has decided yet: it is between staff, so it is only given for the catch-up.
/// </summary>
public sealed record ThreadFacts(ThreadMoment Moment, string WaitingOn, int Reopened = 0, string? ReassignReason = null);
