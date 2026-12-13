using System.Globalization;
using System.Text;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IAuditLogService
{
    Task<PagedResult<AuditLogEntryDto>> ListAsync(AuditLogQuery query, CancellationToken cancellationToken);

    /// <summary>Every line that matches the filters (newest first, at most <see cref="AuditLogService.MaxExportRows"/>) as a CSV file.</summary>
    Task<AuditLogExport> ExportAsync(AuditLogQuery query, CancellationToken cancellationToken);
}

/// <summary>Read-only view of the append-only audit trail: what Admins did to accounts and to the catalogue.</summary>
public sealed class AuditLogService(AppDbContext db, TimeProvider clock) : IAuditLogService
{
    public const string UsersArea = "users";
    public const string CatalogArea = "catalog";
    public const int MaxExportRows = 5000;

    public static readonly IReadOnlyList<string> Areas = [UsersArea, CatalogArea];

    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    public async Task<PagedResult<AuditLogEntryDto>> ListAsync(AuditLogQuery query, CancellationToken cancellationToken)
    {
        var entries = Filter(query);
        var total = await entries.CountAsync(cancellationToken);
        var items = await Ordered(entries)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<AuditLogEntryDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<AuditLogExport> ExportAsync(AuditLogQuery query, CancellationToken cancellationToken)
    {
        var entries = Filter(query);
        var total = await entries.CountAsync(cancellationToken);
        var rows = await Ordered(entries).Take(MaxExportRows).ToListAsync(cancellationToken);

        var csv = new StringBuilder();
        csv.Append("When (UTC),Area,Action,Done by,Done to,Subject,Detail\r\n");
        foreach (var row in rows)
        {
            csv.Append(string.Join(',', new[]
            {
                Cell(row.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                Cell(row.Area),
                Cell(row.Action),
                Cell(row.ActorName),
                Cell(row.TargetName),
                Cell(row.Subject),
                Cell(row.Detail),
            }));
            csv.Append("\r\n");
        }

        var fileName = $"audit-log-{clock.GetUtcNow():yyyyMMdd-HHmm}.csv";
        // A byte order mark makes Excel read the file as UTF-8.
        var content = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return new AuditLogExport(content, fileName, rows.Count, total > rows.Count);
    }

    private IQueryable<AuditEntry> Filter(AuditLogQuery query)
    {
        var entries = db.AuditEntries.AsNoTracking();

        if (query.Area == UsersArea)
        {
            entries = entries.Where(entry => entry.SubjectType == null);
        }
        else if (query.Area == CatalogArea)
        {
            entries = entries.Where(entry => entry.SubjectType != null);
        }

        if (!string.IsNullOrEmpty(query.Action))
        {
            entries = entries.Where(entry => entry.Action == query.Action);
        }

        if (query.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            entries = entries.Where(entry => entry.CreatedAt >= start);
        }

        if (query.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            entries = entries.Where(entry => entry.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            entries = entries.Where(entry =>
                (entry.Detail != null && entry.Detail.Contains(text))
                || (entry.Actor != null && entry.Actor.FullName.Contains(text))
                || (entry.TargetUser != null && entry.TargetUser.FullName.Contains(text)));
        }

        return entries;
    }

    private static IQueryable<AuditLogEntryDto> Ordered(IQueryable<AuditEntry> entries) =>
        entries
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Select(entry => new AuditLogEntryDto(
                entry.Id,
                entry.Action,
                entry.SubjectType == null ? "Users" : "Catalog",
                entry.Actor != null ? entry.Actor.FullName : null,
                entry.TargetUser != null ? entry.TargetUser.FullName : null,
                entry.SubjectType,
                entry.Detail,
                entry.CreatedAt));

    /// <summary>
    /// Quotes a CSV cell. A cell that starts like a formula gets a leading apostrophe, so a spreadsheet shows the text
    /// instead of running it (an Admin can type such text into a name or a description).
    /// </summary>
    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = value.IndexOfAny(FormulaStarts) == 0 ? "'" + value : value;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
