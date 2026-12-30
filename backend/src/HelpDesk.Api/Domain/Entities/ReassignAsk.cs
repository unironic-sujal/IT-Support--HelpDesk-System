using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// An Assignee asked for a request to be given to someone else, and why. Only an Admin assigns (US-8.4), so this is a question to
/// them and changes nothing by itself: the request stays with the Assignee and its clock keeps running. At most one is pending for a
/// request. The reason is between support staff and is never shown to the Requester.
/// </summary>
public class ReassignAsk
{
    public int Id { get; set; }

    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public int AskedById { get; set; }

    public ApplicationUser? AskedBy { get; set; }

    public string Reason { get; set; } = string.Empty;

    public DateTimeOffset AskedAt { get; set; }

    public ReassignAskOutcome Outcome { get; set; } = ReassignAskOutcome.Pending;

    /// <summary>Who ended it: the Admin who decided, the Assignee who took it back, or whoever closed the request.</summary>
    public int? ClosedById { get; set; }

    public ApplicationUser? ClosedBy { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}
