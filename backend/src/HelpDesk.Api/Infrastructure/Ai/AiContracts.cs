using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>An AI answer. IsFallback is true when the rule-based fallback produced it.</summary>
public sealed record AiResult<T>(T Value, bool IsFallback, string Source);

public sealed record ReasonCheck(bool IsClear, string Tip);

/// <summary>
/// The only data a provider receives for a summary or a reason check (US-11.1 AC6): the text to work on, with private details
/// already replaced by placeholders, and the name of the sub-category. Never an asset tag, a token or another request.
/// The text is untrusted data (AC7).
/// </summary>
public sealed record AiRequest(string Text, string? SubCategory);

/// <summary>One message of an intake conversation. The text is already redacted.</summary>
public sealed record IntakeMessage(bool FromUser, string Text);

/// <summary>A sub-category as the intake assistant sees it: what it is for and which details a request for it needs.</summary>
public sealed record IntakeSubCategory(int Id, string Name, string Description, FieldRule AssetTag, FieldRule DeviceType, bool NeedsTargetSystem, bool NeedsVpnDetails);

/// <summary>The conversation so far (redacted), the sub-categories to choose from and today's date, so "next Monday" can be worked out.</summary>
public sealed record IntakeRequest(IReadOnlyList<IntakeMessage> Messages, IReadOnlyList<IntakeSubCategory> SubCategories, DateOnly Today);

/// <summary>
/// What a provider makes of the conversation: the next thing to say and the draft so far. It is only a proposal. Every value
/// is checked against the catalog's rules before anyone sees it, and the provider never decides whether the draft is complete.
/// </summary>
public sealed record IntakeTurn(
    string Reply,
    int? SubCategoryId,
    string? Title,
    string? Description,
    string? AssetTag,
    string? DeviceType,
    string? TargetSystem,
    string? VpnStartDate,
    int? VpnMonths,
    string? VpnReason);

/// <summary>Adapter contract. A real provider implements this and may throw; the service handles failures.</summary>
public interface IAiProvider
{
    Task<string> SummarizeAsync(AiRequest request, int maxLines, CancellationToken cancellationToken);

    Task<ReasonCheck> CheckReasonAsync(AiRequest request, CancellationToken cancellationToken);

    Task<IntakeTurn> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken);
}

/// <summary>What the rest of the application uses. It never throws because of the provider.</summary>
public interface IAiService
{
    Task<AiResult<string>> SummarizeAsync(string text, int maxLines, string? subCategory = null, CancellationToken cancellationToken = default);

    Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, string? subCategory = null, CancellationToken cancellationToken = default);

    Task<AiResult<IntakeTurn>> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken = default);
}
