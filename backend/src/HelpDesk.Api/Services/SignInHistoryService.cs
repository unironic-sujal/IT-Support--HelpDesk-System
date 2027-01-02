using HelpDesk.Api.Common;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ISignInHistoryService
{
    Task<PagedResult<SignInEventDto>> ListAsync(SignInHistoryQuery query, CancellationToken cancellationToken);

    /// <summary>Every line that matches the filters (newest first, at most <see cref="SignInHistoryService.MaxExportRows"/>) as a CSV file.</summary>
    Task<CsvExport> ExportAsync(SignInHistoryQuery query, CancellationToken cancellationToken);

    /// <summary>Deletes the lines that are older than <see cref="SignInHistoryService.KeepFor"/> and returns how many there were.</summary>
    Task<int> DeleteOldAsync(CancellationToken cancellationToken);
}

/// <summary>Who tried to sign in, when, from where and how it ended. For Admins only.</summary>
public sealed class SignInHistoryService(AppDbContext db, TimeProvider clock, ILogger<SignInHistoryService> logger) : ISignInHistoryService
{
    public const string Failed = "Failed";
    public const int MaxExportRows = 5000;

    /// <summary>Long enough to look back at something strange, and no longer: the lines hold IP addresses.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    public static readonly IReadOnlyList<string> Results = [Failed, .. Enum.GetNames<SignInOutcome>()];

    private const int DeleteBatch = 1000;

    public async Task<PagedResult<SignInEventDto>> ListAsync(SignInHistoryQuery query, CancellationToken cancellationToken)
    {
        var events = Filter(query);
        var total = await events.CountAsync(cancellationToken);
        var items = await Ordered(events)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<SignInEventDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<CsvExport> ExportAsync(SignInHistoryQuery query, CancellationToken cancellationToken)
    {
        var events = Filter(query);
        var total = await events.CountAsync(cancellationToken);
        var rows = await Ordered(events).Take(MaxExportRows).ToListAsync(cancellationToken);

        var content = CsvFile.Build(
            "When (UTC),Result,Person,Email,IP address,Device",
            rows.Select(row => new[] { CsvFile.Time(row.CreatedAt), row.Outcome.ToString(), row.UserName, row.Email, row.IpAddress, row.Device }));
        return new CsvExport(content, $"sign-in-history-{clock.GetUtcNow():yyyyMMdd-HHmm}.csv", rows.Count, total > rows.Count);
    }

    public async Task<int> DeleteOldAsync(CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow() - KeepFor;
        var deleted = 0;
        while (true)
        {
            // In parts, so that a large clean-up never locks the table that every sign-in writes to for long.
            var old = await db.SignInEvents
                .Where(item => item.CreatedAt < before)
                .OrderBy(item => item.CreatedAt)
                .Take(DeleteBatch)
                .ToListAsync(cancellationToken);
            if (old.Count == 0)
            {
                break;
            }

            db.SignInEvents.RemoveRange(old);
            await db.SaveChangesAsync(cancellationToken);
            deleted += old.Count;
        }

        if (deleted > 0)
        {
            logger.LogInformation("Deleted {Count} lines of the sign-in history older than {Days} days", deleted, KeepFor.TotalDays);
        }

        return deleted;
    }

    private IQueryable<SignInEvent> Filter(SignInHistoryQuery query)
    {
        var events = db.SignInEvents.AsNoTracking();

        if (query.Result == Failed)
        {
            events = events.Where(item => item.Outcome != SignInOutcome.SignedIn);
        }
        else if (Enum.TryParse<SignInOutcome>(query.Result, out var outcome))
        {
            events = events.Where(item => item.Outcome == outcome);
        }

        if (query.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            events = events.Where(item => item.CreatedAt >= start);
        }

        if (query.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            events = events.Where(item => item.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            events = events.Where(item =>
                item.Email.Contains(text)
                || (item.IpAddress != null && item.IpAddress.Contains(text))
                || (item.User != null && item.User.FullName.Contains(text)));
        }

        return events;
    }

    private static IQueryable<SignInEventDto> Ordered(IQueryable<SignInEvent> events) =>
        events
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .Select(item => new SignInEventDto(
                item.Id,
                item.Outcome,
                item.User != null ? item.User.FullName : null,
                item.Email,
                item.IpAddress,
                item.Device,
                item.CreatedAt));
}
