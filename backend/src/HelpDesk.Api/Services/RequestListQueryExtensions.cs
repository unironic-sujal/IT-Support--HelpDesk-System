using System.Linq.Expressions;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>Turns a <see cref="RequestListQuery"/> into filters and ordering. Every request list uses it.</summary>
public static class RequestListQueryExtensions
{
    private const string LikeEscape = "\\";

    /// <summary>Applies the filters. It only ever narrows a query, so it can never widen what a role may see.</summary>
    public static IQueryable<Request> ApplyFilters(this IQueryable<Request> source, RequestListQuery query)
    {
        if (query.Status is { } status)
        {
            source = source.Where(request => request.Status == status);
        }

        if (query.Priority is { } priority)
        {
            source = source.Where(request => request.Priority == priority);
        }

        if (query.SubCategoryId is { } subCategoryId)
        {
            source = source.Where(request => request.SubCategoryId == subCategoryId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            source = source.Where(request =>
                EF.Functions.Like(request.Title, pattern, LikeEscape)
                || EF.Functions.Like(request.Reference, pattern, LikeEscape)
                || EF.Functions.Like(request.Requester!.FullName, pattern, LikeEscape));
        }

        if (query.CreatedFrom is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            source = source.Where(request => request.CreatedAt >= start);
        }

        if (query.CreatedTo is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            source = source.Where(request => request.CreatedAt < end);
        }

        return source;
    }

    /// <summary>The Admin quick views of US-6.3. Like every filter it only narrows the query.</summary>
    public static IQueryable<Request> ApplyQuickView(this IQueryable<Request> source, AdminQuickView view, DateTimeOffset now, IReadOnlyCollection<int>? approvalsWaitingTooLong = null) => view switch
    {
        AdminQuickView.Unassigned => source.Where(request => request.AssigneeId == null && request.Status != RequestStatus.Resolved),
        AdminQuickView.WaitingForApproval => source.Where(request => request.Status == RequestStatus.BlockedWaitingForApproval && request.HoldReason == HoldReason.Approval),
        AdminQuickView.Overdue => source.Where(request => request.Status != RequestStatus.Resolved && request.SlaDueAt != null && request.SlaDueAt < now),
        AdminQuickView.Open => source.Where(request => request.Status != RequestStatus.Resolved),
        AdminQuickView.AtRisk => source.Where(request => request.Status != RequestStatus.Resolved && request.SlaAtRiskAt != null && request.SlaAtRiskAt <= now && request.SlaDueAt != null && request.SlaDueAt >= now),
        AdminQuickView.Reopened => source.Where(request => request.ReopenCount > 0),
        AdminQuickView.ApprovalWaitingTooLong => source.Where(request => (approvalsWaitingTooLong ?? Array.Empty<int>()).Contains(request.Id)),
        _ => source,
    };

    /// <summary>Orders by the chosen column. The id is always the last key so paging is stable.</summary>
    public static IOrderedQueryable<Request> ApplySort(this IQueryable<Request> source, RequestListQuery query) =>
        (query.Sort, query.Descending) switch
        {
            (RequestSortField.Reference, true) => source.OrderByDescending(request => request.RequestNumber),
            (RequestSortField.Reference, false) => source.OrderBy(request => request.RequestNumber),
            (RequestSortField.Priority, true) => source.OrderByDescending(request => request.Priority).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (RequestSortField.Priority, false) => source.OrderBy(request => request.Priority).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (RequestSortField.Status, true) => source.OrderByDescending(request => request.Status).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (RequestSortField.Status, false) => source.OrderBy(request => request.Status).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (RequestSortField.Urgency, false) => source.OrderBy(request => request.Priority).ThenBy(request => request.SlaDueAt == null).ThenBy(request => request.SlaDueAt).ThenBy(request => request.CreatedAt).ThenBy(request => request.Id),
            (RequestSortField.Urgency, true) => source.OrderByDescending(request => request.Priority).ThenByDescending(request => request.SlaDueAt == null).ThenByDescending(request => request.SlaDueAt).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (_, true) => source.OrderByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            (_, false) => source.OrderBy(request => request.CreatedAt).ThenBy(request => request.Id),
        };

    /// <summary>
    /// The Assignee's queue. By urgency it is priority first, as everywhere, but inside a priority the requests the Requester has
    /// answered come before the rest: their clock is stopped, so without a due time they would sink to the end and be missed.
    /// </summary>
    public static IOrderedQueryable<Request> ApplyQueueSort(this IQueryable<Request> source, RequestListQuery query, Expression<Func<Request, bool>> replied) =>
        (query.Sort, query.Descending) switch
        {
            (RequestSortField.Urgency, false) => source.OrderBy(request => request.Priority).ThenByDescending(replied).ThenBy(request => request.SlaDueAt == null).ThenBy(request => request.SlaDueAt).ThenBy(request => request.CreatedAt).ThenBy(request => request.Id),
            (RequestSortField.Urgency, true) => source.OrderByDescending(request => request.Priority).ThenBy(replied).ThenByDescending(request => request.SlaDueAt == null).ThenByDescending(request => request.SlaDueAt).ThenByDescending(request => request.CreatedAt).ThenByDescending(request => request.Id),
            _ => source.ApplySort(query),
        };

    /// <summary>Makes the characters that mean something to LIKE match themselves.</summary>
    private static string EscapeLike(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal)
        .Replace("_", "\\_", StringComparison.Ordinal)
        .Replace("[", "\\[", StringComparison.Ordinal);
}
