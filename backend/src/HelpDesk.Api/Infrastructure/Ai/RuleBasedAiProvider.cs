namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>Deterministic provider. It is the default and the fallback, and it never fails.</summary>
public sealed class RuleBasedAiProvider : IAiProvider
{
    public const string Name = "RuleBased";

    private const int MaxLineLength = 160;

    public Task<string> SummarizeAsync(string text, int maxLines, CancellationToken cancellationToken)
    {
        var lines = text
            .ReplaceLineEndings(" ")
            .Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(Math.Max(1, maxLines))
            .Select(sentence => sentence.Length > MaxLineLength ? sentence[..MaxLineLength].TrimEnd() + "..." : sentence);

        return Task.FromResult(string.Join(Environment.NewLine, lines));
    }

    public Task<ReasonCheck> CheckReasonAsync(string reason, CancellationToken cancellationToken)
    {
        var words = reason.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

        var check = reason.Trim().Length >= 20 && words >= 5
            ? new ReasonCheck(true, "The reason looks clear.")
            : new ReasonCheck(false, "Add more detail: say what you need the access for and why.");

        return Task.FromResult(check);
    }
}
