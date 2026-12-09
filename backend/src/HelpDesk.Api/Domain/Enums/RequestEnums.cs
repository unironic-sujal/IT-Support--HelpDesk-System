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
}
