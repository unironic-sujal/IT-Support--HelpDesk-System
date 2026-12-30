using System.Globalization;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>One Assignee or Admin with the numbers of their work, as the database has them.</summary>
public sealed record PictureStaff(
    int Id,
    string Name,
    string Role,
    bool Active,
    bool Available,
    int Open,
    int Overdue,
    int AtRisk,
    int WaitingForRequester,
    int ResolvedLast30Days,
    double? AverageRating,
    int Ratings,
    int SubCategories,
    int RequesterReplied);

/// <summary>A sub-category with its open work and who can take it.</summary>
public sealed record PictureSubCategory(int Id, string Name, int Open, int Unassigned, int Linked, int Available);

/// <summary>
/// Everything the Admin's assistant always knows, counted by the code from the database: the numbers of the whole help desk, the staff and
/// their work, the sub-categories and who can take them, and the few figures the attention rules need. It holds real names; the context
/// turns them into placeholders before a model sees any of it.
/// </summary>
public sealed record AdminPicture(
    AdminCounts Counts,
    IReadOnlyList<PictureStaff> Staff,
    IReadOnlyList<PictureSubCategory> SubCategories,
    DateTimeOffset? OldestUnassignedAt,
    int RepliesWaitingTooLong,
    int ReplyWaitingWorkingDays,
    int AnswersNotPickedUp,
    DateTimeOffset? OldestReassignAskAt,
    double? RecentRatingAverage,
    int RecentRatingCount,
    int ReopenedLast7Days,
    int AccountResetsLast24Hours,
    int DeactivationsLast24Hours);

public static class AdminPictureLoader
{
    public const int RecentRatingDays = 14;
    public const int StaffRatingDays = 30;

    /// <summary>An answer from the Requester that leaves the request on hold this long has been missed: the clock is stopped, so nothing else warns about it.</summary>
    public const int AnswerMissedAfterHours = 24;

    public static async Task<AdminPicture> LoadAsync(AppDbContext db, ISettingsService settings, DateTimeOffset now, TimeSpan offset, CancellationToken cancellationToken)
    {
        var todayStart = new DateTimeOffset((now + offset).Date, offset).ToUniversalTime();
        var last7 = now.AddDays(-7);
        var last24 = now.AddHours(-24);
        var last30 = now.AddDays(-StaffRatingDays);

        var raw = await db.Requests.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Open = group.Count(request => request.Status != RequestStatus.Resolved),
                New = group.Count(request => request.Status == RequestStatus.New),
                InProgress = group.Count(request => request.Status == RequestStatus.InProgress),
                Approval = group.Count(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Approval),
                ThirdParty = group.Count(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.ThirdParty),
                Unassigned = group.Count(request => request.AssigneeId == null && request.Status != RequestStatus.Resolved),
                Overdue = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now),
                AtRisk = group.Count(request => request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
                ReopenedOpen = group.Count(request => request.Status != RequestStatus.Resolved && request.ReopenCount > 0),
                CreatedToday = group.Count(request => request.CreatedAt >= todayStart),
                ResolvedToday = group.Count(request => request.ResolvedAt != null && request.ResolvedAt >= todayStart),
                Created7 = group.Count(request => request.CreatedAt >= last7),
                Resolved7 = group.Count(request => request.ResolvedAt != null && request.ResolvedAt >= last7),
            })
            .FirstOrDefaultAsync(cancellationToken);

        var tooLong = await AdminQueue.ApprovalsWaitingTooLongAsync(db, settings, now, cancellationToken);
        var reassignAsks = await db.ReassignAsks.AsNoTracking().Where(ask => ask.Outcome == ReassignAskOutcome.Pending).Select(ask => ask.AskedAt).ToListAsync(cancellationToken);

        // Holds for information, told apart by whose turn it is. Counted apart: SQL Server cannot count over a subquery.
        var held = await db.Requests.AsNoTracking()
            .Where(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Information)
            .Select(request => new { request.Id, request.AssigneeId, request.UpdatedAt })
            .ToListAsync(cancellationToken);
        var replied = held.Count == 0 ? [] : (await db.Requests.AsNoTracking().Where(RequesterReplies.HasReplied(db)).Select(request => request.Id).ToListAsync(cancellationToken)).ToHashSet();
        var counts = raw is null
            ? new AdminCounts(0, 0, 0, 0, 0, 0, 0, 0, 0, tooLong.Count, 0, 0, 0, 0, 0)
            : new AdminCounts(
                raw.Open, raw.New, raw.InProgress, raw.Approval, held.Count(request => !replied.Contains(request.Id)), raw.ThirdParty, raw.Unassigned, raw.Overdue, raw.AtRisk,
                tooLong.Count, raw.ReopenedOpen, raw.CreatedToday, raw.ResolvedToday, raw.Created7, raw.Resolved7, reassignAsks.Count, held.Count(request => replied.Contains(request.Id)));

        // Staff: every Assignee and every active Admin, with the work each holds.
        var people = await (
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            where role.Name == Roles.Assignee || (role.Name == Roles.Admin && user.IsActive)
            select new { user.Id, user.FullName, Role = role.Name!, user.IsActive, user.IsAvailable })
            .ToListAsync(cancellationToken);

        var load = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId != null && request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.AssigneeId!.Value)
            .Select(group => new
            {
                Id = group.Key,
                Open = group.Count(),
                Overdue = group.Count(request => request.SlaDueAt != null && request.SlaDueAt < now),
                AtRisk = group.Count(request => request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var resolved30 = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId != null && request.Status == RequestStatus.Resolved && request.ResolvedAt >= last30)
            .GroupBy(request => request.AssigneeId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Id, row => row.Count, cancellationToken);

        var ratings30 = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= last30 && rating.Request!.AssigneeId != null)
            .GroupBy(rating => rating.Request!.AssigneeId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count(), Average = group.Average(rating => (double)rating.Score) })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var links = await db.AssigneeSubCategories.AsNoTracking()
            .Select(link => new { link.AssigneeId, link.SubCategoryId })
            .ToListAsync(cancellationToken);

        var staff = people
            .Select(person =>
            {
                load.TryGetValue(person.Id, out var work);
                ratings30.TryGetValue(person.Id, out var rating);
                return new PictureStaff(
                    person.Id,
                    person.FullName,
                    person.Role,
                    person.IsActive,
                    person.IsAvailable,
                    work?.Open ?? 0,
                    work?.Overdue ?? 0,
                    work?.AtRisk ?? 0,
                    held.Count(request => request.AssigneeId == person.Id && !replied.Contains(request.Id)),
                    resolved30.GetValueOrDefault(person.Id),
                    rating is null ? null : Math.Round(rating.Average, 1),
                    rating?.Count ?? 0,
                    links.Count(link => link.AssigneeId == person.Id),
                    held.Count(request => request.AssigneeId == person.Id && replied.Contains(request.Id)));
            })
            .Where(person => person.Active || person.Open > 0)
            .OrderByDescending(person => person.Open)
            .ThenByDescending(person => person.Overdue)
            .ThenBy(person => person.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Sub-categories and who can take them. Only an active, available Assignee counts as able to take a request.
        var subCategories = await db.SubCategories.AsNoTracking().Where(subCategory => subCategory.IsActive).OrderBy(subCategory => subCategory.SortOrder).Select(subCategory => new { subCategory.Id, subCategory.Name }).ToListAsync(cancellationToken);
        var openBySub = await db.Requests.AsNoTracking()
            .Where(request => request.Status != RequestStatus.Resolved)
            .GroupBy(request => request.SubCategoryId)
            .Select(group => new { Id = group.Key, Open = group.Count(), Unassigned = group.Count(request => request.AssigneeId == null) })
            .ToDictionaryAsync(row => row.Id, cancellationToken);
        var takers = people.Where(person => person.Role == Roles.Assignee).ToDictionary(person => person.Id);

        var subs = subCategories
            .Select(subCategory =>
            {
                openBySub.TryGetValue(subCategory.Id, out var open);
                var linked = links.Where(link => link.SubCategoryId == subCategory.Id && takers.ContainsKey(link.AssigneeId)).Select(link => takers[link.AssigneeId]).ToList();
                return new PictureSubCategory(
                    subCategory.Id,
                    subCategory.Name,
                    open?.Open ?? 0,
                    open?.Unassigned ?? 0,
                    linked.Count(person => person.IsActive),
                    linked.Count(person => person.IsActive && person.IsAvailable));
            })
            .ToList();

        var oldestUnassigned = await db.Requests.AsNoTracking()
            .Where(request => request.AssigneeId == null && request.Status != RequestStatus.Resolved)
            .MinAsync(request => (DateTimeOffset?)request.CreatedAt, cancellationToken);

        // A question that waited longer than the reminder time and is still unanswered: the same moment the Requester's own reminder is due.
        var awaited = held.Where(request => !replied.Contains(request.Id)).ToList();
        var waitingTooLong = 0;
        if (awaited.Count > 0)
        {
            var ids = awaited.Select(request => request.Id).ToList();
            var starts = (await db.RequestHistories.AsNoTracking()
                    .Where(entry => ids.Contains(entry.RequestId) && entry.EventType == HistoryEventType.StatusChanged)
                    .Select(entry => new { entry.RequestId, entry.CreatedAt })
                    .ToListAsync(cancellationToken))
                .GroupBy(entry => entry.RequestId)
                .ToDictionary(group => group.Key, group => group.Max(entry => entry.CreatedAt));
            waitingTooLong = awaited.Count(request => ReplyReminderService.DueAt(starts.GetValueOrDefault(request.Id, request.UpdatedAt), settings) <= now);
        }

        var missed = await AnswersNotPickedUpAsync(db, replied, now.AddHours(-AnswerMissedAfterHours), cancellationToken);

        var recent = await db.RequestRatings.AsNoTracking()
            .Where(rating => rating.RatedAt >= now.AddDays(-RecentRatingDays))
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Average = group.Average(rating => (double)rating.Score) })
            .FirstOrDefaultAsync(cancellationToken);

        var reopened = await db.RequestHistories.AsNoTracking().CountAsync(entry => entry.EventType == HistoryEventType.Reopened && entry.CreatedAt >= last7, cancellationToken);
        var audit = await db.AuditEntries.AsNoTracking()
            .Where(entry => entry.CreatedAt >= last24)
            .GroupBy(entry => entry.Action)
            .Select(group => new { Action = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return new AdminPicture(
            counts,
            staff,
            subs,
            oldestUnassigned,
            waitingTooLong,
            settings.GetInt(SettingKeys.ReplyReminderAfterWorkingDays),
            missed,
            reassignAsks.Count == 0 ? null : reassignAsks.Min(),
            recent is null ? null : Math.Round(recent.Average, 1),
            recent?.Count ?? 0,
            reopened,
            audit.Where(item => item.Action is AuditActions.PasswordSet or AuditActions.PasswordReset or AuditActions.UserUnlocked).Sum(item => item.Count),
            audit.Where(item => item.Action == AuditActions.UserDeactivated).Sum(item => item.Count));
    }

    /// <summary>How many of the answered requests got their answer (the first message after support last wrote) before the given moment.</summary>
    private static async Task<int> AnswersNotPickedUpAsync(AppDbContext db, HashSet<int> replied, DateTimeOffset before, CancellationToken cancellationToken)
    {
        if (replied.Count == 0)
        {
            return 0;
        }

        var ids = replied.ToList();
        var comments = await db.RequestComments.AsNoTracking()
            .Where(comment => ids.Contains(comment.RequestId) && !comment.IsInternal)
            .OrderByDescending(comment => comment.CreatedAt)
            .ThenByDescending(comment => comment.Id)
            .Select(comment => new { comment.RequestId, ByRequester = comment.AuthorId == comment.Request!.RequesterId, comment.CreatedAt })
            .ToListAsync(cancellationToken);

        return comments
            .GroupBy(comment => comment.RequestId)
            .Count(thread => thread.TakeWhile(comment => comment.ByRequester).LastOrDefault() is { } first && first.CreatedAt <= before);
    }
}

/// <summary>
/// What needs the Admin's attention, found by fixed rules and worded by the code from the picture: nothing here is a model's opinion. A
/// person appears through <paramref name="who"/>, so the same rules word the lines for a model (placeholders) and for the screen (names).
/// </summary>
public static class AdminAttentionRules
{
    private const int HeavyOpenMinimum = 8;
    private const double HeavyOpenFactor = 2.5;
    private const int OverdueShareMinimum = 3;

    public static IReadOnlyList<AdminAttentionItem> Build(AdminPicture picture, DateTimeOffset now, Func<PictureStaff, string> who)
    {
        var items = new List<AdminAttentionItem>();
        var counts = picture.Counts;

        string Plural(int value, string one, string many) => $"{value.ToString(CultureInfo.InvariantCulture)} {(value == 1 ? one : many)}";
        static AdminLink Link(string screen, params (string Name, string Value)[] filters) =>
            new(screen, null, filters.ToDictionary(filter => filter.Name, filter => filter.Value, StringComparer.Ordinal));

        foreach (var gap in picture.SubCategories.Where(sub => sub.Open > 0 && sub.Available == 0).OrderByDescending(sub => sub.Open))
        {
            var reason = gap.Linked == 0 ? "no Assignee is linked to it" : $"none of its {Plural(gap.Linked, "Assignee", "Assignees")} is available";
            items.Add(new AdminAttentionItem("high", $"{gap.Name} has {Plural(gap.Open, "open request", "open requests")} and nobody can take new ones: {reason}.", Link(AdminLinks.Routing)));
        }

        if (counts.Unassigned > 0)
        {
            var age = picture.OldestUnassignedAt is { } oldest ? $", the oldest for {Duration(now - oldest)}" : string.Empty;
            items.Add(new AdminAttentionItem(
                picture.OldestUnassignedAt is { } since && now - since > TimeSpan.FromHours(4) ? "high" : "medium",
                $"{Plural(counts.Unassigned, "open request has", "open requests have")} no Assignee{age}.",
                Link(AdminLinks.Requests, ("view", "Unassigned"))));
        }

        if (counts.Overdue > 0)
        {
            items.Add(new AdminAttentionItem("high", $"{Plural(counts.Overdue, "request is", "requests are")} overdue.", Link(AdminLinks.Requests, ("view", "Overdue"))));

            var heaviest = picture.Staff.OrderByDescending(person => person.Overdue).FirstOrDefault();
            if (heaviest is { } person && person.Overdue >= OverdueShareMinimum && person.Overdue * 2 >= counts.Overdue)
            {
                items.Add(new AdminAttentionItem(
                    "medium",
                    $"{who(person)} holds {person.Overdue.ToString(CultureInfo.InvariantCulture)} of the {counts.Overdue.ToString(CultureInfo.InvariantCulture)} overdue requests.",
                    Link(AdminLinks.Requests, ("view", "Overdue"), ("assignee", who(person)))));
            }
        }

        if (counts.AtRisk > 0)
        {
            items.Add(new AdminAttentionItem("medium", $"{Plural(counts.AtRisk, "request is", "requests are")} at risk of missing {(counts.AtRisk == 1 ? "its" : "their")} target.", Link(AdminLinks.Requests, ("view", "AtRisk"))));
        }

        if (counts.ApprovalsTooLong > 0)
        {
            items.Add(new AdminAttentionItem("high", $"{Plural(counts.ApprovalsTooLong, "approval has", "approvals have")} waited longer than the reminder time.", Link(AdminLinks.Requests, ("view", "ApprovalWaitingTooLong"))));
        }

        if (counts.ReassignAsked > 0)
        {
            var age = picture.OldestReassignAskAt is { } asked ? $" ({(counts.ReassignAsked == 1 ? "asked" : "the oldest asked")} {Duration(now - asked)} ago)" : string.Empty;
            items.Add(new AdminAttentionItem(
                "medium",
                $"{Plural(counts.ReassignAsked, "request has an Assignee who asks for it", "requests have an Assignee who asks for them")} to be given to someone else{age}.",
                Link(AdminLinks.Requests, ("view", "ReassignAsked"))));
        }

        if (picture.AnswersNotPickedUp > 0)
        {
            items.Add(new AdminAttentionItem(
                "medium",
                $"{Plural(picture.AnswersNotPickedUp, "request is", "requests are")} still on hold although the Requester answered more than {AdminPictureLoader.AnswerMissedAfterHours.ToString(CultureInfo.InvariantCulture)} hours ago.",
                Link(AdminLinks.Requests, ("status", "BlockedWaitingForApproval"))));
        }

        foreach (var person in picture.Staff.Where(person => person is { Role: "Assignee", Available: false } && person.Open > 0))
        {
            items.Add(new AdminAttentionItem(
                "medium",
                $"{who(person)} is marked not available but still has {Plural(person.Open, "open request", "open requests")}.",
                Link(AdminLinks.Requests, ("assignee", who(person)), ("view", "Open"))));
        }

        var working = picture.Staff.Where(person => person is { Role: "Assignee", Active: true }).ToList();
        if (working.Count >= 2)
        {
            var average = working.Average(person => person.Open);
            var busiest = working.OrderByDescending(person => person.Open).First();
            if (busiest.Open >= HeavyOpenMinimum && busiest.Open >= average * HeavyOpenFactor)
            {
                items.Add(new AdminAttentionItem(
                    "medium",
                    $"{who(busiest)} has {busiest.Open.ToString(CultureInfo.InvariantCulture)} open requests, the others about {Math.Round(working.Where(person => person.Id != busiest.Id).Average(person => person.Open)).ToString(CultureInfo.InvariantCulture)} each.",
                    Link(AdminLinks.Requests, ("assignee", who(busiest)), ("view", "Open"))));
            }
        }

        if (picture.RepliesWaitingTooLong > 0)
        {
            items.Add(new AdminAttentionItem(
                "info",
                $"{Plural(picture.RepliesWaitingTooLong, "request has", "requests have")} waited more than {picture.ReplyWaitingWorkingDays.ToString(CultureInfo.InvariantCulture)} working days for the Requester's reply.",
                Link(AdminLinks.Requests, ("status", "BlockedWaitingForApproval"))));
        }

        if (picture.RecentRatingCount >= 3 && picture.RecentRatingAverage is < 3.0)
        {
            items.Add(new AdminAttentionItem(
                "medium",
                $"Satisfaction is low: {picture.RecentRatingAverage.Value.ToString("0.0", CultureInfo.InvariantCulture)} of 5 from {picture.RecentRatingCount.ToString(CultureInfo.InvariantCulture)} ratings in the last {AdminPictureLoader.RecentRatingDays.ToString(CultureInfo.InvariantCulture)} days.",
                Link(AdminLinks.Trends)));
        }

        if (picture.ReopenedLast7Days >= 3)
        {
            items.Add(new AdminAttentionItem("info", $"{Plural(picture.ReopenedLast7Days, "request was", "requests were")} reopened in the last 7 days.", Link(AdminLinks.Requests, ("view", "Reopened"))));
        }

        if (picture.AccountResetsLast24Hours >= 5)
        {
            items.Add(new AdminAttentionItem("info", $"{Plural(picture.AccountResetsLast24Hours, "password was", "passwords were")} set or {(picture.AccountResetsLast24Hours == 1 ? "account" : "accounts")} unlocked in the last 24 hours.", Link(AdminLinks.Audit)));
        }

        if (picture.DeactivationsLast24Hours >= 3)
        {
            items.Add(new AdminAttentionItem("info", $"{Plural(picture.DeactivationsLast24Hours, "account was", "accounts were")} deactivated in the last 24 hours.", Link(AdminLinks.Audit, ("action", AuditActions.UserDeactivated))));
        }

        return items
            .Select((item, index) => (Item: item, Index: index))
            .OrderBy(pair => pair.Item.Severity switch { "high" => 0, "medium" => 1, _ => 2 })
            .ThenBy(pair => pair.Index)
            .Select(pair => pair.Item)
            .ToList();
    }

    private static string Duration(TimeSpan span) => span.TotalHours < 1
        ? $"{Math.Max(1, (int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture)} minutes"
        : span.TotalDays < 2 ? $"{((int)span.TotalHours).ToString(CultureInfo.InvariantCulture)} hours" : $"{((int)span.TotalDays).ToString(CultureInfo.InvariantCulture)} days";
}
