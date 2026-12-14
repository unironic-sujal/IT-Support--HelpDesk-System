using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IReportService
{
    Task<DashboardDto> GetDashboardAsync(CancellationToken cancellationToken);

    Task<VolumeReportDto> GetVolumesAsync(VolumeReportQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// The Admin's Dashboard and reports (Module 15). Every figure comes from a grouped query, never one query per row (US-15.5 AC2).
/// The queue counts come from <see cref="AdminQueue"/>, the same code the All Requests tabs use.
/// </summary>
public sealed class ReportService(AppDbContext db, ISettingsService settings, TimeProvider clock, IAiFeatures aiFeatures) : IReportService
{
    public const int AverageResolveWindowDays = 30;
    public const int MaxRangeDays = 366;

    public async Task<DashboardDto> GetDashboardAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var tooLong = await AdminQueue.ApprovalsWaitingTooLongAsync(db, settings, now, cancellationToken);
        var counts = await AdminQueue.CountAsync(db, now, tooLong, cancellationToken);

        var statusRows = await db.Requests.AsNoTracking()
            .GroupBy(request => request.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var priorityRows = await db.Requests.AsNoTracking()
            .Where(request => request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.Priority)
            .Select(group => new { Priority = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var vpnDays = settings.GetInt(SettingKeys.ReportsVpnExpiringSoonDays);
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        return new DashboardDto(
            now,
            counts,
            Enum.GetValues<RequestStatus>().Select(status => new StatusCountDto(status, statusRows.FirstOrDefault(row => row.Status == status)?.Count ?? 0)).ToList(),
            Enum.GetValues<Priority>().OrderByDescending(priority => priority).Select(priority => new PriorityCountDto(priority, priorityRows.FirstOrDefault(row => row.Priority == priority)?.Count ?? 0)).ToList(),
            await OpenOutagesAsync(now, cancellationToken),
            await db.Requests.AsNoTracking().CountAsync(request => request.SubCategory!.IsOutage && request.Status == RequestStatus.Resolved, cancellationToken),
            await WorkloadAsync(now, cancellationToken),
            await ExpiringVpnAsync(today, vpnDays, cancellationToken),
            vpnDays,
            await AverageResolveMinutesAsync(now.AddDays(-AverageResolveWindowDays), now, null, cancellationToken),
            AverageResolveWindowDays,
            settings.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays),
            await SatisfactionAsync(now.AddDays(-AverageResolveWindowDays), cancellationToken),
            await AiUsageAsync(now.AddDays(-AverageResolveWindowDays), cancellationToken));
    }

    private async Task<AiUsageDto?> AiUsageAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (!aiFeatures.IntakeEnabled && !aiFeatures.AssigneeSuggestionEnabled && !aiFeatures.WorkbenchEnabled && !aiFeatures.DigestEnabled)
        {
            return null;
        }

        var rows = await db.AiInteractions.AsNoTracking()
            .Where(item => item.CreatedAt >= since)
            .GroupBy(item => new { item.Kind, item.Outcome })
            .Select(group => new { group.Key.Kind, group.Key.Outcome, Count = group.Count() })
            .ToListAsync(cancellationToken);

        int Count(AiInteractionKind kind, AiInteractionOutcome? outcome = null) =>
            rows.Where(row => row.Kind == kind && (outcome is null || row.Outcome == outcome)).Sum(row => row.Count);

        return new AiUsageDto(
            AverageResolveWindowDays,
            aiFeatures.IntakeEnabled,
            Count(AiInteractionKind.Intake),
            Count(AiInteractionKind.Intake, AiInteractionOutcome.Used),
            aiFeatures.AssigneeSuggestionEnabled,
            Count(AiInteractionKind.AssigneeSuggestion),
            Count(AiInteractionKind.AssigneeSuggestion, AiInteractionOutcome.Used),
            aiFeatures.WorkbenchEnabled,
            Count(AiInteractionKind.PrioritySuggestion),
            Count(AiInteractionKind.PrioritySuggestion, AiInteractionOutcome.Used),
            Count(AiInteractionKind.CatchUp),
            Count(AiInteractionKind.ReplyDraft),
            Count(AiInteractionKind.ReplyDraft, AiInteractionOutcome.Used),
            aiFeatures.DigestEnabled,
            Count(AiInteractionKind.Digest));
    }

    public async Task<VolumeReportDto> GetVolumesAsync(VolumeReportQuery query, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var to = query.To ?? today;
        var from = query.From ?? to.AddDays(-29);
        var (start, end) = Bounds(from, to);

        var created = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= start && request.CreatedAt < end)
            .GroupBy(request => request.CreatedAt.Date)
            .Select(group => new { Day = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var resolved = await db.Requests.AsNoTracking()
            .Where(request => request.ResolvedAt != null && request.ResolvedAt >= start && request.ResolvedAt < end)
            .GroupBy(request => request.ResolvedAt!.Value.Date)
            .Select(group => new { Day = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var createdByDay = created.ToDictionary(row => DateOnly.FromDateTime(row.Day), row => row.Count);
        var resolvedByDay = resolved.ToDictionary(row => DateOnly.FromDateTime(row.Day), row => row.Count);

        var points = new List<VolumePointDto>();
        var step = query.Granularity == ReportGranularity.Week ? 7 : 1;
        for (var period = FirstPeriod(from, query.Granularity); period <= to; period = period.AddDays(step))
        {
            var days = Enumerable.Range(0, step).Select(period.AddDays).Where(day => day >= from && day <= to).ToList();
            points.Add(new VolumePointDto(period, days.Sum(day => createdByDay.GetValueOrDefault(day)), days.Sum(day => resolvedByDay.GetValueOrDefault(day))));
        }

        var perSubCategory = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= start && request.CreatedAt < end)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { SubCategoryId = group.Key, Created = group.Count(), Resolved = group.Count(request => request.Status == RequestStatus.Resolved) })
            .ToListAsync(cancellationToken);
        var names = await db.SubCategories.AsNoTracking().ToDictionaryAsync(subCategory => subCategory.Id, subCategory => new { subCategory.Name, subCategory.SortOrder }, cancellationToken);

        var resolvedRows = await db.Requests.AsNoTracking()
            .Where(request => request.ResolvedAt != null && request.ResolvedAt >= start && request.ResolvedAt < end)
            .Select(request => new { request.SubCategoryId, request.CreatedAt, ResolvedAt = request.ResolvedAt!.Value })
            .ToListAsync(cancellationToken);

        var bySubCategory = perSubCategory
            .OrderBy(row => names[row.SubCategoryId].SortOrder)
            .Select(row => new SubCategoryVolumeDto(
                row.SubCategoryId,
                names[row.SubCategoryId].Name,
                row.Created,
                row.Resolved,
                Percent(row.Resolved, row.Created),
                AverageMinutes(resolvedRows.Where(item => item.SubCategoryId == row.SubCategoryId).Select(item => (item.CreatedAt, item.ResolvedAt)))))
            .ToList();

        var current = await SummaryAsync(from, to, cancellationToken);
        var length = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        var previous = await SummaryAsync(previousTo.AddDays(1 - length), previousTo, cancellationToken);

        return new VolumeReportDto(
            from,
            to,
            query.Granularity,
            current.Created,
            current.Resolved,
            current.CompletionPercent,
            current.AverageResolveMinutes,
            current.SlaMetPercent,
            current.SatisfactionAverage,
            current.SatisfactionCount,
            previous,
            points,
            bySubCategory);
    }

    /// <summary>The headline figures of the days from..to, both included. The range and the one before it are worked out by this one method so they are comparable.</summary>
    private async Task<PeriodSummaryDto> SummaryAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var (start, end) = Bounds(from, to);

        var raised = await db.Requests.AsNoTracking()
            .Where(request => request.CreatedAt >= start && request.CreatedAt < end)
            .GroupBy(_ => 1)
            .Select(group => new { Created = group.Count(), Completed = group.Count(request => request.Status == RequestStatus.Resolved) })
            .FirstOrDefaultAsync(cancellationToken);

        var resolvedRows = await db.Requests.AsNoTracking()
            .Where(request => request.ResolvedAt != null && request.ResolvedAt >= start && request.ResolvedAt < end)
            .Select(request => new { request.CreatedAt, ResolvedAt = request.ResolvedAt!.Value, request.SlaConsumedSeconds, request.SlaTargetMinutes })
            .ToListAsync(cancellationToken);

        var scores = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= start && rating.RatedAt < end)
            .Select(rating => (int)rating.Score)
            .ToListAsync(cancellationToken);

        // A resolved request met its target when the time its clock ran is within the target: the same test as SlaCalculator.Evaluate.
        var met = resolvedRows.Count(row => row.SlaConsumedSeconds <= row.SlaTargetMinutes * 60L);

        return new PeriodSummaryDto(
            from,
            to,
            raised?.Created ?? 0,
            resolvedRows.Count,
            Percent(raised?.Completed ?? 0, raised?.Created ?? 0),
            AverageMinutes(resolvedRows.Select(row => (row.CreatedAt, row.ResolvedAt))),
            Percent(met, resolvedRows.Count),
            scores.Count == 0 ? null : Math.Round(scores.Average(), 1),
            scores.Count);
    }

    /// <summary>The first instant of the first day and the first instant after the last day, in UTC.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End) Bounds(DateOnly from, DateOnly to) =>
        (new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));

    private async Task<IReadOnlyList<OutageDto>> OpenOutagesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        var rows = await db.Requests.AsNoTracking()
            .Where(request => request.SubCategory!.IsOutage && request.Status != RequestStatus.Resolved)
            .OrderByDescending(request => request.Priority)
            .ThenBy(request => request.CreatedAt)
            .Select(request => new { Request = request, AssigneeName = request.Assignee != null ? request.Assignee.FullName : null })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row =>
            {
                var sla = SlaCalculator.Evaluate(row.Request, now, atRiskPercent);
                return new OutageDto(row.Request.Id, row.Request.Reference, row.Request.Title, row.Request.SubCategoryId, row.Request.Priority, row.AssigneeName, sla.State, sla.RemainingMinutes);
            })
            .ToList();
    }

    private async Task<IReadOnlyList<WorkloadDto>> WorkloadAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var assignees = await (
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            where role.Name == Roles.Assignee && user.IsActive
            orderby user.FullName
            select new { user.Id, user.FullName, user.IsAvailable }).ToListAsync(cancellationToken);

        var load = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId != null && request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.AssigneeId!.Value)
            .Select(group => new
            {
                AssigneeId = group.Key,
                Open = group.Count(),
                Overdue = group.Count(request => request.SlaDueAt != null && request.SlaDueAt < now),
            })
            .ToDictionaryAsync(row => row.AssigneeId, cancellationToken);

        return assignees
            .Select(assignee => new WorkloadDto(
                assignee.Id,
                assignee.FullName,
                assignee.IsAvailable,
                load.TryGetValue(assignee.Id, out var row) ? row.Open : 0,
                row?.Overdue ?? 0))
            .ToList();
    }

    private async Task<IReadOnlyList<ExpiringVpnDto>> ExpiringVpnAsync(DateOnly today, int days, CancellationToken cancellationToken)
    {
        var last = today.AddDays(days);
        var rows = await db.Requests.AsNoTracking()
            .Where(request => request.VpnExpiryDate != null && request.VpnExpiryDate >= today && request.VpnExpiryDate <= last)
            .OrderBy(request => request.VpnExpiryDate)
            .ThenBy(request => request.Id)
            .Select(request => new { request.Id, request.Reference, RequesterName = request.Requester!.FullName, request.Title, Expiry = request.VpnExpiryDate!.Value })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new ExpiringVpnDto(row.Id, row.Reference, row.RequesterName, row.Title, row.Expiry, row.Expiry.DayNumber - today.DayNumber)).ToList();
    }

    private async Task<SatisfactionDto> SatisfactionAsync(DateTimeOffset from, CancellationToken cancellationToken)
    {
        var scores = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= from)
            .Select(rating => (int)rating.Score)
            .ToListAsync(cancellationToken);

        return new SatisfactionDto(scores.Count == 0 ? null : Math.Round(scores.Average(), 1), scores.Count, AverageResolveWindowDays);
    }

    private async Task<int?> AverageResolveMinutesAsync(DateTimeOffset from, DateTimeOffset to, int? subCategoryId, CancellationToken cancellationToken)
    {
        var rows = await db.Requests.AsNoTracking()
            .Where(request => request.ResolvedAt != null && request.ResolvedAt >= from && request.ResolvedAt <= to && (subCategoryId == null || request.SubCategoryId == subCategoryId))
            .Select(request => new { request.CreatedAt, ResolvedAt = request.ResolvedAt!.Value })
            .ToListAsync(cancellationToken);

        return AverageMinutes(rows.Select(row => (row.CreatedAt, row.ResolvedAt)));
    }

    /// <summary>Whole minutes from raising to resolving, averaged. Null when nothing was resolved.</summary>
    private static int? AverageMinutes(IEnumerable<(DateTimeOffset Created, DateTimeOffset Resolved)> items)
    {
        var minutes = items.Select(item => (item.Resolved - item.Created).TotalMinutes).ToList();
        return minutes.Count == 0 ? null : (int)Math.Round(minutes.Average());
    }

    private static int? Percent(int part, int whole) => whole == 0 ? null : (int)Math.Round(100.0 * part / whole);

    /// <summary>The Monday of the week for weekly buckets, or the day itself.</summary>
    private static DateOnly FirstPeriod(DateOnly from, ReportGranularity granularity) =>
        granularity == ReportGranularity.Week ? from.AddDays(-(((int)from.DayOfWeek + 6) % 7)) : from;
}
