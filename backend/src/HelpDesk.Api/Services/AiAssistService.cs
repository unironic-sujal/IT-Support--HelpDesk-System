using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IAiAssistService
{
    /// <summary>US-11.3: says whether the VPN reason is clear. Advice only: it never blocks a request.</summary>
    Task<ReasonCheckDto> CheckReasonAsync(CheckReasonDto dto, CancellationToken cancellationToken);

    /// <summary>
    /// US-11.2: a summary of at most two lines for the approver, or null when there is nothing useful to add
    /// (no reason, the AI failed, or the summary only repeats the reason). It never replaces the reason.
    /// </summary>
    Task<string?> SummariseReasonAsync(string? reason, string subCategory, CancellationToken cancellationToken);
}

public sealed class AiAssistService(AppDbContext db, IAiService ai) : IAiAssistService
{
    /// <summary>A redaction session that knows the people in the directory, so a name in a reason is not sent to a model.</summary>
    private async Task<AiRedactionSession> NewSessionAsync(CancellationToken cancellationToken) =>
        new(await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken));

    public const string SuggestionLabel = "AI suggestion";
    public const int SummaryLines = 2;

    public async Task<ReasonCheckDto> CheckReasonAsync(CheckReasonDto dto, CancellationToken cancellationToken)
    {
        var subCategory = await db.SubCategories
            .AsNoTracking()
            .Where(item => item.Id == dto.SubCategoryId)
            .Select(item => item.Name)
            .FirstOrDefaultAsync(cancellationToken);

        var session = await NewSessionAsync(cancellationToken);
        var result = await ai.CheckReasonAsync(session.Redact(dto.Reason, 500), subCategory, cancellationToken);

        // When the AI failed, the rule-based answer stands in for it in the logs only: the screen shows nothing (US-11.3 AC3).
        return result.IsFallback
            ? new ReasonCheckDto(false, null, null, SuggestionLabel)
            : new ReasonCheckDto(true, result.Value.IsClear, session.Restore(result.Value.Tip), SuggestionLabel);
    }

    public async Task<string?> SummariseReasonAsync(string? reason, string subCategory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var session = await NewSessionAsync(cancellationToken);
        var result = await ai.SummarizeAsync(session.Redact(reason, 500), SummaryLines, subCategory, cancellationToken);
        if (result.IsFallback)
        {
            return null;
        }

        var summary = session.Restore(result.Value).Trim();
        return summary.Length == 0 || IsSameText(summary, reason) ? null : summary;
    }

    private static bool IsSameText(string summary, string reason) =>
        Normalise(summary) == Normalise(reason);

    private static string Normalise(string value) =>
        string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
