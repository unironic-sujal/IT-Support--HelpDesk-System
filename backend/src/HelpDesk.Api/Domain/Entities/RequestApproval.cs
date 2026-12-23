using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// One approval asked for a request. A request can have several over its life but only one pending at a time.
/// The approver is recorded when the approval starts, so a later change of manager does not move it (DD-12).
/// </summary>
public class RequestApproval
{
    public int Id { get; set; }

    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public ApprovalKind Kind { get; set; }

    public int ApproverId { get; set; }

    public ApplicationUser? Approver { get; set; }

    public ApproverType ApproverType { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Who asked for it: the Assignee (or Admin) who put the request on hold. Empty when the sub-category asked for it.</summary>
    public int? RequestedById { get; set; }

    public ApplicationUser? RequestedBy { get; set; }

    /// <summary>What the person who asked wrote to the approver, so the approver does not have to hunt for it in the conversation.</summary>
    public string? RequestNote { get; set; }

    public ApprovalDecision Decision { get; set; } = ApprovalDecision.Pending;

    public int? DecidedById { get; set; }

    public ApplicationUser? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? DecisionReason { get; set; }

    /// <summary>A short AI summary of the VPN reason, kept so the email, the reminder and the screen show the same text.</summary>
    public string? AiSummary { get; set; }

    /// <summary>Set once when the reminder goes out, so a restart never sends it twice (US-9.6 AC3).</summary>
    public DateTimeOffset? ReminderSentAt { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
