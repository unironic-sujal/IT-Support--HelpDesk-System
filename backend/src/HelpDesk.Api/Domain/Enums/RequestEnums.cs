namespace HelpDesk.Api.Domain.Enums;

public enum RequestStatus : byte
{
    New = 1,
    InProgress = 2,
    BlockedWaitingForApproval = 3,
    Resolved = 4,
}

public enum HoldReason : byte
{
    Approval = 1,
    Information = 2,
    ThirdParty = 3,
}

public enum ResolutionType : byte
{
    Completed = 1,
    RejectedByApprover = 2,
}

public enum DeviceType : byte
{
    Laptop = 1,
    Desktop = 2,
    Monitor = 3,
    Printer = 4,
    Mobile = 5,
    Other = 6,
}

public enum HistoryEventType : byte
{
    Created = 1,
    StatusChanged = 2,
    PriorityChanged = 3,
    Assigned = 4,
    ApprovalRequested = 5,
    Approved = 6,
    Rejected = 7,
    Reopened = 8,
    ReminderSent = 9,
    VpnExpirySet = 10,

    /// <summary>The Requester rated the resolution. The score is the new value, the comment the reason.</summary>
    Rated = 11,
}

public enum ApprovalKind : byte
{
    /// <summary>The sub-category needs approval before any work starts (Account &amp; Access, VPN Access).</summary>
    SubCategoryApproval = 1,

    /// <summary>An Assignee put the request on hold to get an Admin's authorisation (US-9.7).</summary>
    AssigneeHold = 2,
}

public enum ApproverType : byte
{
    ReportingManager = 1,

    /// <summary>The requester has no reporting manager, so an Admin approves (DD-12).</summary>
    AdminFallback = 2,

    Admin = 3,
}

public enum ApprovalDecision : byte
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
}
