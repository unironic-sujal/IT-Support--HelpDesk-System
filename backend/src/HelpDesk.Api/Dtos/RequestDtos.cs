using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

public sealed record CreateRequestDto(
    string Title,
    string Description,
    int SubCategoryId,
    string? AssetTag,
    DeviceType? DeviceType,
    string? TargetSystem,
    decimal? VpnDurationMonths = null,
    DateOnly? VpnStartDate = null,
    string? VpnReason = null,
    long? AssistantInteractionId = null);

/// <summary>A row of the My Requests list. NeedsReply: support asked a question and the Requester has not answered it yet.</summary>
public sealed record RequestListItemDto(
    int Id,
    string Reference,
    string Title,
    string SubCategory,
    Priority Priority,
    RequestStatus Status,
    HoldReason? HoldReason,
    string? AssetTag,
    string? AssigneeName,
    DateTimeOffset CreatedAt,
    bool NeedsReply);

public sealed record RequestDetailDto(
    int Id,
    string Reference,
    string Title,
    string Description,
    string Category,
    string SubCategory,
    Priority Priority,
    RequestStatus Status,
    HoldReason? HoldReason,
    string RequesterName,
    string? AssigneeName,
    string? AssetTag,
    DeviceType? DeviceType,
    string? TargetSystem,
    DateOnly? VpnStartDate,
    int? VpnDurationMonths,
    string? VpnReason,
    DateOnly? VpnExpiryDate,
    ApprovalDto? Approval,
    int SlaTargetMinutes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt,
    Priority MinimumPriority,
    int ReopenCount,
    SlaDto Sla,
    IReadOnlyList<RequestAction> Actions,
    IReadOnlyList<PriorityOptionDto> PriorityOptions,
    IReadOnlyList<AssigneeOptionDto> AssigneeOptions,
    RatingDto? Rating,
    string RowVersion,
    bool RequesterReplied,
    PendingReassignAskDto? ReassignAsk);

/// <summary>
/// The approval asked for a request: the pending one, or else the latest decided one. The AI summary is plain text
/// and is shown as such, labelled as AI-generated (US-11.2).
/// </summary>
public sealed record ApprovalDto(
    int Id,
    ApprovalKind Kind,
    string ApproverName,
    ApproverType ApproverType,
    DateTimeOffset RequestedAt,
    ApprovalDecision Decision,
    string? DecidedByName,
    DateTimeOffset? DecidedAt,
    string? DecisionReason,
    string? AiSummary,
    string? RequestedByName,
    string? RequestNote);

/// <summary>A request waiting for the signed-in user's decision, with what they need to decide (US-9.2).</summary>
public sealed record PendingApprovalDto(
    int ApprovalId,
    int RequestId,
    string Reference,
    string Title,
    string SubCategory,
    string RequesterName,
    ApprovalKind Kind,
    ApproverType ApproverType,
    DateTimeOffset RequestedAt,
    string? RequestedByAssigneeName,
    string? RequestNote,
    string Justification,
    string? TargetSystem,
    DateOnly? VpnStartDate,
    int? VpnDurationMonths,
    DateOnly? VpnEndDate,
    string? AiSummary,
    string RowVersion,
    bool IsOverdue = false);

/// <summary>What the Pending Approvals screen and the menu need: whether to show it, and how many wait.</summary>
public sealed record ApprovalSummaryDto(bool CanApprove, int PendingCount, int ReminderAfterWorkingDays);

/// <summary>The approver approves. The reason is optional (US-9.4 AC1).</summary>
public sealed record ApproveRequestDto(string? Reason, string? RowVersion);

/// <summary>A rejection always carries the reason (US-9.5 AC1).</summary>
public sealed record RejectRequestDto(string Reason, string? RowVersion);

/// <summary>An Assignee an Admin can give the request to, with their current workload.</summary>
public sealed record AssigneeOptionDto(int Id, string FullName, int OpenRequests, bool IsAvailable, bool IsCurrent);

/// <summary>A priority the viewer may change the request to, with the SLA target it brings.</summary>
public sealed record PriorityOptionDto(Priority Priority, int SlaTargetMinutes);

/// <summary>The SLA clock as text-ready numbers. Remaining is negative once the target has passed.</summary>
public sealed record SlaDto(SlaState State, DateTimeOffset? DueAt, int TargetMinutes, int UsedMinutes, int RemainingMinutes);

public sealed record HistoryEntryDto(
    long Id,
    HistoryEventType EventType,
    string? OldValue,
    string? NewValue,
    string? Reason,
    string ActorName,
    DateTimeOffset CreatedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

/// <summary>A row of the Assigned Requests list. RequesterReplied: the request is on hold for information and the Requester has answered.</summary>
public sealed record AssignedRequestItemDto(
    int Id,
    string Reference,
    string Title,
    string SubCategory,
    string RequesterName,
    Priority Priority,
    RequestStatus Status,
    HoldReason? HoldReason,
    SlaDto Sla,
    DateTimeOffset CreatedAt,
    bool RequesterReplied);

/// <summary>The quick views of the Assigned Requests list. A status chosen as well narrows the view further.</summary>
public enum AssignedQuickView
{
    /// <summary>Everything not resolved yet. A chosen status replaces it, so Resolved can still be listed.</summary>
    Open,

    /// <summary>Every request, the resolved ones included.</summary>
    All,

    /// <summary>On hold for information, and the Requester has answered: the work can go on.</summary>
    RequesterReplied,

    /// <summary>Open requests that used 80% of their SLA target but are not overdue yet.</summary>
    AtRisk,

    /// <summary>Open requests whose SLA target has passed.</summary>
    Overdue,
}

/// <summary>The filters of the Assigned Requests list: the shared ones and the quick view.</summary>
public sealed class AssignedRequestsQuery : RequestListQuery
{
    public AssignedQuickView View { get; set; } = AssignedQuickView.Open;
}

/// <summary>The quick views of the Admin's All Requests list (US-6.3).</summary>
public enum AdminQuickView
{
    All,

    /// <summary>Open requests nobody has been given.</summary>
    Unassigned,

    /// <summary>Blocked / Waiting with the reason Approval.</summary>
    WaitingForApproval,

    /// <summary>Open requests whose SLA target has passed.</summary>
    Overdue,

    /// <summary>Everything not resolved yet.</summary>
    Open,

    /// <summary>Open requests that used 80% of their SLA target but are not overdue yet.</summary>
    AtRisk,

    /// <summary>Requests that were reopened at least once.</summary>
    Reopened,

    /// <summary>Waiting for an approval that has gone past the reminder time (US-15.1 AC2).</summary>
    ApprovalWaitingTooLong,

    /// <summary>Its Assignee asked for it to be given to someone else, and no Admin has decided yet.</summary>
    ReassignAsked,

    /// <summary>On hold for information although the Requester has answered, so its Assignee can go on.</summary>
    RequesterReplied,
}

/// <summary>The filters only an Admin has (US-6.4 AC2), on top of the shared ones.</summary>
public sealed class AllRequestsQuery : RequestListQuery
{
    public AdminQuickView View { get; set; } = AdminQuickView.All;

    public int? AssigneeId { get; set; }
}

/// <summary>A row of the Admin's All Requests list. RequesterReplied: the request is on hold for information and the Requester has answered.</summary>
public sealed record AllRequestItemDto(
    int Id,
    string Reference,
    string Title,
    string SubCategory,
    string RequesterName,
    Priority Priority,
    RequestStatus Status,
    HoldReason? HoldReason,
    int? AssigneeId,
    string? AssigneeName,
    bool IsOverdue,
    DateTimeOffset CreatedAt,
    bool ReassignAsked,
    bool RequesterReplied);

/// <summary>The counts on the quick-view tabs. They ignore the other filters.</summary>
public sealed record AllRequestsSummaryDto(
    int All,
    int Open,
    int Unassigned,
    int WaitingForApproval,
    int ApprovalWaitingTooLong,
    int AtRisk,
    int Overdue,
    int Reopened,
    int Resolved,
    int ReassignAsked,
    int RequesterReplied);

/// <summary>
/// The numbers shown above the Assigned Requests list and on its quick views. They ignore the other filters. AtRisk leaves out the
/// overdue ones, as it does for an Admin. Resolved is of all time, as the Resolved view lists. IsAvailable and SubCategories (the names
/// of the active ones this Assignee is linked to) say whether new requests come to them; only an Admin changes either (US-8.2).
/// </summary>
public sealed record AssignedSummaryDto(
    int Open,
    int AtRisk,
    int OnHold,
    int ResolvedThisWeek,
    int Overdue,
    int RequesterReplied,
    int Total,
    int New,
    int InProgress,
    int Resolved,
    bool IsAvailable,
    IReadOnlyList<string> SubCategories);

/// <summary>
/// The numbers shown above the My Requests list. NeedsReply counts the requests that wait for the Requester's answer.
/// Total, New, InProgress and Resolved (of all time) are the counts on the quick views.
/// </summary>
public sealed record MyRequestsSummaryDto(
    int Active,
    int WaitingForResponse,
    int ResolvedLast30Days,
    int NeedsReply,
    int Total,
    int New,
    int InProgress,
    int Resolved);

/// <summary>The filters of the My Requests list: the shared ones, only the requests that are not resolved, and only the requests that wait for the Requester's answer.</summary>
public sealed class MyRequestsQuery : RequestListQuery
{
    /// <summary>Every status except Resolved: the requests still being worked on.</summary>
    public bool Open { get; set; }

    /// <summary>On hold for information and not answered yet: support asked a question and waits for the answer.</summary>
    public bool NeedsReply { get; set; }
}

public enum RequestSortField
{
    Created,
    Reference,
    Priority,
    Status,

    /// <summary>Most urgent first: priority, then the nearest SLA due time. The Assigned Requests default.</summary>
    Urgency,
}

/// <summary>Filters, search, sort and paging shared by every request list (US-6.4).</summary>
public class RequestListQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 10;

    public RequestStatus? Status { get; set; }

    public Priority? Priority { get; set; }

    public int? SubCategoryId { get; set; }

    /// <summary>Matches the reference or part of the title.</summary>
    public string? Search { get; set; }

    /// <summary>First day to include (UTC).</summary>
    public DateOnly? CreatedFrom { get; set; }

    /// <summary>Last day to include (UTC).</summary>
    public DateOnly? CreatedTo { get; set; }

    public RequestSortField Sort { get; set; } = RequestSortField.Created;

    public bool Descending { get; set; } = true;
}

/// <summary>One attachment as the request page lists it (US-12.3 AC1). The stored name never leaves the server.</summary>
public sealed record AttachmentDto(int Id, string FileName, string ContentType, long SizeBytes, string UploadedByName, DateTimeOffset CreatedAt, bool CanRemove);

/// <summary>What the upload form checks before it sends anything. The server checks the same again.</summary>
public sealed record AttachmentRulesDto(long MaxFileSizeBytes, int MaxFilesPerRequest, IReadOnlyList<string> AllowedExtensions);
