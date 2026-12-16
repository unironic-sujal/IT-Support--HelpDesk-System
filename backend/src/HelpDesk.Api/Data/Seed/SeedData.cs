using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Data.Seed;

public static class SeedData
{
    /// <summary>Fixed timestamp for every HasData row so migrations are stable.</summary>
    public static readonly DateTimeOffset Timestamp = new(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);

    public static readonly Category[] Categories =
    [
        new()
        {
            Id = 1,
            Name = "IT Support",
            Description = "IT support requests: hardware, software, network, accounts, access and VPN.",
            IsActive = true,
            CreatedAt = Timestamp,
        },
    ];

    public static readonly SubCategory[] SubCategories =
    [
        Sub(1, "Hardware", "Faults with laptops, desktops, monitors, keyboards and other devices. Example: “My laptop will not turn on after the update.”", Priority.Medium, Priority.Low, false, FieldRule.Required, FieldRule.Required, false, false),
        Sub(2, "Software Installation", "Request to install or update approved software. Example: “Please install Visual Studio on my machine.”", Priority.Medium, Priority.Low, false, FieldRule.Optional, FieldRule.Optional, false, false),
        Sub(3, "Network / Wi-Fi", "Connectivity problems for one user or device, such as dropped Wi-Fi, no internet or slow network. Example: “I cannot connect to the office VPN from home.”", Priority.Medium, Priority.Low, false, FieldRule.Optional, FieldRule.Optional, false, false),
        Sub(4, "Server / Network Outage", "A server or network service is down or unreachable for many users or a whole location", Priority.High, Priority.High, false, FieldRule.Hidden, FieldRule.Hidden, false, false, isOutage: true),
        Sub(5, "Account & Access", "New account, permission change, or access to a system, application or shared folder", Priority.Medium, Priority.Low, true, FieldRule.Hidden, FieldRule.Hidden, true, false),
        Sub(6, "Password Reset & Account Unlock", "The user is locked out or has forgotten a password and needs their own account recovered", Priority.Medium, Priority.Low, false, FieldRule.Hidden, FieldRule.Hidden, false, false),
        Sub(7, "VPN Access", "Time-limited remote access for 1 to 3 months. Example: “VPN access for 3 months, 1 Dec to 28 Feb, for a client project.”", Priority.Medium, Priority.Low, true, FieldRule.Hidden, FieldRule.Hidden, false, true),
        Sub(8, "Email & Collaboration", "Mailbox, Outlook, calendar or Teams problems, plus distribution list and shared mailbox requests", Priority.Medium, Priority.Low, false, FieldRule.Hidden, FieldRule.Hidden, false, false),
        Sub(9, "Printer & Peripherals", "Printer, scanner and other peripheral faults or set-up", Priority.Low, Priority.Low, false, FieldRule.Required, FieldRule.Required, false, false),
    ];

    public static readonly AppSetting[] Settings =
    [
        Setting("Sla.Critical.Minutes", "240", "int", "Resolution target for Critical requests, in minutes (DD-7)."),
        Setting("Sla.High.Minutes", "480", "int", "Resolution target for High requests, in minutes (DD-7)."),
        Setting("Sla.Medium.Minutes", "1440", "int", "Resolution target for Medium requests, in minutes (DD-7)."),
        Setting("Sla.Low.Minutes", "4320", "int", "Resolution target for Low requests, in minutes (DD-7)."),
        Setting("Sla.AtRiskPercent", "80", "int", "Percent of the SLA target after which a request is At risk (DD-7)."),
        Setting("Auth.MaxFailedAccessAttempts", "5", "int", "Failed logins before the account is locked (US-1.2)."),
        Setting("Auth.LockoutMinutes", "15", "int", "Lockout duration in minutes (DD-11)."),
        Setting("Auth.JwtExpiryMinutes", "60", "int", "JWT lifetime in minutes (DD-10)."),
        Setting("Auth.LoginRateLimitPerMinute", "10", "int", "Login attempts allowed per minute per client (TS-10)."),
        Setting("Upload.MaxFileSizeBytes", "5242880", "int", "Largest attachment in bytes, 5 MB (DD-22)."),
        Setting("Upload.MaxFilesPerRequest", "5", "int", "Most attachments on one request (DD-22)."),
        Setting("Upload.AllowedExtensions", "png,jpg,jpeg,pdf,txt,log", "string", "Allowed attachment extensions (DD-22)."),
        Setting("Approval.ReminderAfterWorkingDays", "2", "int", "Working days before the approval reminder is sent (DD-6)."),
        Setting("Reply.ReminderAfterWorkingDays", "2", "int", "Working days support waits for a Requester's answer before the Requester gets one reminder."),
        Setting("Calendar.WorkingDays", "Mon,Tue,Wed,Thu,Fri", "string", "Working days used for reminders (DD-6)."),
        Setting("Reports.VpnExpiringSoonDays", "14", "int", "Window for the expiring VPN access report (DD-27)."),
        Setting("Ai.IntakeEnabled", "true", "bool", "Requesters can describe a problem to the assistant, which drafts the request for them."),
        Setting("Ai.AssigneeSuggestionEnabled", "true", "bool", "Admins are shown a suggested Assignee when they assign or reassign a request."),
        Setting("Ai.WorkbenchEnabled", "true", "bool", "Assignees and Admins get AI help on a request, such as a suggested priority."),
        Setting("Ai.DigestEnabled", "true", "bool", "Admins can ask for a short written digest of the last days on the Operations Dashboard."),
        Setting("Ai.AssistantEnabled", "true", "bool", "Assignees can chat with an assistant that knows their own queue and answers questions about it."),
        Setting("Ai.RequesterAssistantEnabled", "true", "bool", "Requesters can chat with an assistant that knows their own requests and approvals and answers questions about them."),
        Setting("Ai.AdminAssistantEnabled", "true", "bool", "Admins can chat with an assistant that knows the whole help desk, explains what is going on and sends them to the right screen. It only reads."),
    ];

    private static SubCategory Sub(
        int id,
        string name,
        string description,
        Priority defaultPriority,
        Priority minimumPriority,
        bool requiresApproval,
        FieldRule assetTagRule,
        FieldRule deviceTypeRule,
        bool requiresTargetSystem,
        bool requiresVpnDetails,
        bool isOutage = false) => new()
        {
            Id = id,
            CategoryId = 1,
            Name = name,
            Description = description,
            DefaultPriority = defaultPriority,
            MinimumPriority = minimumPriority,
            RequiresApproval = requiresApproval,
            AssetTagRule = assetTagRule,
            DeviceTypeRule = deviceTypeRule,
            RequiresTargetSystem = requiresTargetSystem,
            RequiresVpnDetails = requiresVpnDetails,
            IsOutage = isOutage,
            IsActive = true,
            SortOrder = id,
            CreatedAt = Timestamp,
        };

    private static AppSetting Setting(string key, string value, string valueType, string description) => new()
    {
        Key = key,
        Value = value,
        ValueType = valueType,
        Description = description,
        UpdatedAt = Timestamp,
    };
}
