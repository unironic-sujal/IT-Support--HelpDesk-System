using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

public sealed record StatusCountDto(RequestStatus Status, int Count);

public sealed record PriorityCountDto(Priority Priority, int Count);

/// <summary>An open request of an outage sub-category, shown on the Dashboard strip (US-14.6).</summary>
public sealed record OutageDto(int Id, string Reference, string Title, int SubCategoryId, Priority Priority, string? AssigneeName, SlaState SlaState, int RemainingMinutes);

/// <summary>An Assignee's load: open and overdue requests and whether they can take work (US-15.3).</summary>
public sealed record WorkloadDto(int AssigneeId, string FullName, bool IsAvailable, int Open, int Overdue);

/// <summary>An approved VPN grant that ends soon (US-15.4 AC1).</summary>
public sealed record ExpiringVpnDto(int RequestId, string Reference, string RequesterName, string Title, DateOnly ExpiryDate, int DaysLeft);

/// <summary>How Requesters rated the requests resolved in the last days. The average is null while nobody has rated.</summary>
public sealed record SatisfactionDto(double? Average, int Count, int WindowDays);

/// <summary>Everything the Operations Dashboard shows (US-15.1 to 15.4, US-14.6).</summary>
public sealed record DashboardDto(
    DateTimeOffset GeneratedAt,
    AllRequestsSummaryDto Counts,
    IReadOnlyList<StatusCountDto> ByStatus,
    IReadOnlyList<PriorityCountDto> OpenByPriority,
    IReadOnlyList<OutageDto> OpenOutages,
    int ResolvedOutages,
    IReadOnlyList<WorkloadDto> Workload,
    IReadOnlyList<ExpiringVpnDto> ExpiringVpn,
    int VpnExpiringWithinDays,
    int? AverageResolveMinutes,
    int AverageResolveWindowDays,
    int ApprovalReminderAfterWorkingDays,
    SatisfactionDto Satisfaction,
    AiUsageDto? AiUsage);

/// <summary>
/// How much the AI help was used over the last days: drafts the assistant made and how many became requests, suggestions shown to an
/// Admin and how many were followed. Counts only. Null when both features are switched off.
/// </summary>
public sealed record AiUsageDto(
    int WindowDays,
    bool IntakeEnabled,
    int IntakeDrafts,
    int IntakeUsed,
    bool SuggestionsEnabled,
    int Suggestions,
    int SuggestionsUsed,
    bool WorkbenchEnabled,
    int PrioritySuggestions,
    int PrioritySuggestionsUsed,
    int CatchUps,
    int ReplyDrafts,
    int ReplyDraftsUsed,
    bool DigestEnabled,
    int Digests);

/// <summary>Which digest to write: the last 7 or the last 30 days.</summary>
public sealed class DigestQuery
{
    public int Days { get; set; } = 7;
}

/// <summary>One of the numbers the digest was written from. Label and value are plain text.</summary>
public sealed record DigestNumberDto(string Label, string Value);

/// <summary>
/// A written digest of the last days for the Admin. Highlights, Watch and Themes may be empty. Numbers are the figures it was made
/// from, so every claim can be checked. Source is "ai" or "basic" and Label says so. Nothing in it names a person.
/// </summary>
public sealed record DigestDto(
    int Days,
    DateTimeOffset GeneratedAt,
    string Headline,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<string> Watch,
    IReadOnlyList<string> Themes,
    IReadOnlyList<DigestNumberDto> Numbers,
    string Source,
    string Label,
    long InteractionId);

public enum ReportGranularity
{
    Day,
    Week,
}

/// <summary>The range of the volume report. Missing dates mean the last 30 days.</summary>
public sealed class VolumeReportQuery
{
    public DateOnly? From { get; set; }

    public DateOnly? To { get; set; }

    public ReportGranularity Granularity { get; set; } = ReportGranularity.Day;
}

public sealed record VolumePointDto(DateOnly PeriodStart, int Created, int Resolved);

public sealed record SubCategoryVolumeDto(int SubCategoryId, string Name, int Created, int ResolvedOfCreated, int? CompletionPercent, int? AverageResolveMinutes);

/// <summary>
/// The headline figures of a stretch of days, so one stretch can be set beside the one before it. Created counts requests raised in
/// it, Resolved counts requests resolved in it. SlaMetPercent is the share of those resolved requests that were resolved within
/// their target. The satisfaction figures come from the ratings given in it. A figure with nothing behind it is null.
/// </summary>
public sealed record PeriodSummaryDto(
    DateOnly From,
    DateOnly To,
    int Created,
    int Resolved,
    int? CompletionPercent,
    int? AverageResolveMinutes,
    int? SlaMetPercent,
    double? SatisfactionAverage,
    int SatisfactionCount);

/// <summary>
/// Requests created and resolved over a range, per day or week and per sub-category (US-15.2, US-15.4 AC3), with the same figures
/// for the stretch of equal length just before it. The top-level figures are the range's own, the same as in Current.
/// </summary>
public sealed record VolumeReportDto(
    DateOnly From,
    DateOnly To,
    ReportGranularity Granularity,
    int Created,
    int Resolved,
    int? CompletionPercent,
    int? AverageResolveMinutes,
    int? SlaMetPercent,
    double? SatisfactionAverage,
    int SatisfactionCount,
    PeriodSummaryDto Previous,
    IReadOnlyList<VolumePointDto> Points,
    IReadOnlyList<SubCategoryVolumeDto> BySubCategory);
