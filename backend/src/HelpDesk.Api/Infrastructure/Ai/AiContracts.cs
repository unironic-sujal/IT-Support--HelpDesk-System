namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>An AI answer. IsFallback is true when the rule-based fallback produced it.</summary>
public sealed record AiResult<T>(T Value, bool IsFallback, string Source);

public sealed record ReasonCheck(bool IsClear, string Tip);

/// <summary>
/// The only data a provider ever receives (US-11.1 AC6): the text to work on and the name of the sub-category.
/// Never a name, an email address, an asset tag, a token or another request. The text is untrusted data (AC7).
/// </summary>
public sealed record AiRequest(string Text, string? SubCategory);

/// <summary>Adapter contract. A real provider implements this and may throw; the service handles failures.</summary>
public interface IAiProvider
{
    Task<string> SummarizeAsync(AiRequest request, int maxLines, CancellationToken cancellationToken);

    Task<ReasonCheck> CheckReasonAsync(AiRequest request, CancellationToken cancellationToken);
}

/// <summary>What the rest of the application uses. It never throws because of the provider.</summary>
public interface IAiService
{
    Task<AiResult<string>> SummarizeAsync(string text, int maxLines, string? subCategory = null, CancellationToken cancellationToken = default);

    Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, string? subCategory = null, CancellationToken cancellationToken = default);
}
