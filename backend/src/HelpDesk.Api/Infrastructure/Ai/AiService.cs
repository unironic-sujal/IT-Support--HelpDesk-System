using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Infrastructure.Ai;

public sealed class AiService(
    RuleBasedAiProvider fallback,
    IServiceProvider services,
    IOptions<AiOptions> options,
    ILogger<AiService> logger) : IAiService
{
    private const int MaxSummaryLength = 500;
    private const int MaxTipLength = 300;

    public Task<AiResult<string>> SummarizeAsync(string text, int maxLines, CancellationToken cancellationToken = default) =>
        RunAsync(
            "Summarize",
            (provider, token) => provider.SummarizeAsync(text, maxLines, token),
            summary => IsSafeText(summary, MaxSummaryLength),
            cancellationToken);

    public Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, CancellationToken cancellationToken = default) =>
        RunAsync(
            "CheckReason",
            (provider, token) => provider.CheckReasonAsync(reason, token),
            check => IsSafeText(check.Tip, MaxTipLength),
            cancellationToken);

    private static bool IsSafeText(string value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !ContainsMarkup(value);

    private static bool ContainsMarkup(string value)
    {
        for (var i = 0; i < value.Length - 1; i++)
        {
            if (value[i] == '<' && (char.IsLetter(value[i + 1]) || value[i + 1] == '/' || value[i + 1] == '!'))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<AiResult<T>> RunAsync<T>(
        string operation,
        Func<IAiProvider, CancellationToken, Task<T>> call,
        Func<T, bool> isValid,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var primary = services.GetKeyedService<IAiProvider>(settings.Provider);

        if (primary is null)
        {
            logger.LogWarning("AI provider {Provider} is not registered. Using the fallback for {Operation}.", settings.Provider, operation);
            return await FallbackAsync(call, cancellationToken);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        try
        {
            var value = await call(primary, timeout.Token);
            if (isValid(value))
            {
                return new AiResult<T>(value, false, settings.Provider);
            }

            logger.LogWarning("AI provider {Provider} returned invalid output for {Operation}. Using the fallback.", settings.Provider, operation);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning(
                "AI provider {Provider} timed out after {Seconds} seconds for {Operation}. Using the fallback.",
                settings.Provider,
                settings.TimeoutSeconds,
                operation);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "AI provider {Provider} failed for {Operation} ({ExceptionType}). Using the fallback.",
                settings.Provider,
                operation,
                exception.GetType().Name);
        }

        return await FallbackAsync(call, cancellationToken);
    }

    private async Task<AiResult<T>> FallbackAsync<T>(Func<IAiProvider, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        var value = await call(fallback, cancellationToken);
        return new AiResult<T>(value, true, RuleBasedAiProvider.Name);
    }
}
