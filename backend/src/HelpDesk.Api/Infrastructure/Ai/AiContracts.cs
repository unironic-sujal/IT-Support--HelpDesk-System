namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>An AI answer. IsFallback is true when the rule-based fallback produced it.</summary>
public sealed record AiResult<T>(T Value, bool IsFallback, string Source);

public sealed record ReasonCheck(bool IsClear, string Tip);

/// <summary>Adapter contract. A real provider implements this and may throw; the service handles failures.</summary>
public interface IAiProvider
{
    Task<string> SummarizeAsync(string text, int maxLines, CancellationToken cancellationToken);

    Task<ReasonCheck> CheckReasonAsync(string reason, CancellationToken cancellationToken);
}

/// <summary>What the rest of the application uses. It never throws because of the provider.</summary>
public interface IAiService
{
    Task<AiResult<string>> SummarizeAsync(string text, int maxLines, CancellationToken cancellationToken = default);

    Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, CancellationToken cancellationToken = default);
}
