namespace HelpDesk.Api.Domain.Constants;

public static class SettingKeys
{
    public const string SlaCritical = "Sla.Critical.Minutes";
    public const string SlaHigh = "Sla.High.Minutes";
    public const string SlaMedium = "Sla.Medium.Minutes";
    public const string SlaLow = "Sla.Low.Minutes";
    public const string SlaAtRiskPercent = "Sla.AtRiskPercent";
    public const string AuthMaxFailedAccessAttempts = "Auth.MaxFailedAccessAttempts";
    public const string AuthLockoutMinutes = "Auth.LockoutMinutes";
    public const string AuthJwtExpiryMinutes = "Auth.JwtExpiryMinutes";
    public const string AuthLoginRateLimitPerMinute = "Auth.LoginRateLimitPerMinute";
    public const string ApprovalReminderAfterWorkingDays = "Approval.ReminderAfterWorkingDays";
    public const string ReplyReminderAfterWorkingDays = "Reply.ReminderAfterWorkingDays";
    public const string UploadMaxFileSizeBytes = "Upload.MaxFileSizeBytes";
    public const string UploadMaxFilesPerRequest = "Upload.MaxFilesPerRequest";
    public const string UploadAllowedExtensions = "Upload.AllowedExtensions";
    public const string ReportsVpnExpiringSoonDays = "Reports.VpnExpiringSoonDays";
    public const string CalendarWorkingDays = "Calendar.WorkingDays";
    public const string AiIntakeEnabled = "Ai.IntakeEnabled";
    public const string AiAssigneeSuggestionEnabled = "Ai.AssigneeSuggestionEnabled";
    public const string AiWorkbenchEnabled = "Ai.WorkbenchEnabled";
    public const string AiDigestEnabled = "Ai.DigestEnabled";
    public const string AiAssistantEnabled = "Ai.AssistantEnabled";
    public const string AiRequesterAssistantEnabled = "Ai.RequesterAssistantEnabled";

    public const string AiAdminAssistantEnabled = "Ai.AdminAssistantEnabled";
}
