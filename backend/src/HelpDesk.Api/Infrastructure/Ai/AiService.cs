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
    private const int MaxSubCategoryLength = 100;
    private const int MaxIntakeMessages = 20;
    private const int MaxReplyLength = 600;
    private const int MaxUrgencyTextLength = 4000;
    private const int MaxThreadMessages = 30;
    private const int MaxCatchUpLines = 3;
    private const int MaxCatchUpLineLength = 220;
    private const int MaxReplyDraftLength = 1200;
    private const int MaxHintLength = 300;
    private const int MaxDraftTitleLength = 300;
    private const int MaxDraftDescriptionLength = 4000;
    private const int MaxDraftFieldLength = 500;
    private const int MaxDigestCommentLength = 500;
    public const int MaxAssistantMessages = 12;
    public const int MaxAssistantQuestionLength = 1000;
    private const int MaxAssistantAnswerLength = 2500;

    public Task<AiResult<string>> SummarizeAsync(string text, int maxLines, string? subCategory = null, CancellationToken cancellationToken = default)
    {
        var request = BuildRequest(text, subCategory);
        var lines = Math.Max(1, maxLines);
        return RunAsync(
            "Summarize",
            (provider, token) => provider.SummarizeAsync(request, lines, token),
            summary => IsSafeText(summary, MaxSummaryLength) && LineCount(summary) <= lines && AiPlaceholders.OnlyKnown(summary, [request.Text]),
            cancellationToken);
    }

    public Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, string? subCategory = null, CancellationToken cancellationToken = default)
    {
        var request = BuildRequest(reason, subCategory);
        return RunAsync(
            "CheckReason",
            (provider, token) => provider.CheckReasonAsync(request, token),
            check => IsSafeText(check.Tip, MaxTipLength) && AiPlaceholders.OnlyKnown(check.Tip, [request.Text]),
            cancellationToken);
    }

    public Task<AiResult<IntakeTurn>> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken = default)
    {
        // The text arrives redacted; it is cleaned again here, so no caller can hand a provider hidden characters.
        var cleaned = request with
        {
            Messages = request.Messages
                .Select(message => message with { Text = AiText.Clean(message.Text) })
                .Where(message => message.Text.Length > 0)
                .TakeLast(MaxIntakeMessages)
                .ToList(),
        };

        return RunAsync(
            "Intake",
            (provider, token) => provider.IntakeTurnAsync(cleaned, token),
            IsUsableTurn,
            cancellationToken);
    }

    public Task<AiResult<IReadOnlyList<string>>> ExplainAssigneeChoiceAsync(AssigneeExplainRequest request, CancellationToken cancellationToken = default)
    {
        var cleaned = request with { SubCategory = AiText.Clean(request.SubCategory, MaxSubCategoryLength) };
        return RunAsync(
            "ExplainAssignee",
            (provider, token) => provider.ExplainAssigneeChoiceAsync(cleaned, token),
            reasons => reasons.Count == cleaned.Candidates.Count
                && reasons.Zip(cleaned.Candidates).All(pair =>
                    IsSafeText(pair.First, AssigneeReasons.MaxLength) && AssigneeReasons.UsesOnlyGivenNumbers(pair.First, pair.Second, cleaned.Days)),
            cancellationToken);
    }

    public Task<AiResult<UrgencyCues>> ReadUrgencyAsync(UrgencyRequest request, CancellationToken cancellationToken = default)
    {
        var cleaned = new UrgencyRequest(AiText.Clean(request.Text, MaxUrgencyTextLength), AiText.Clean(request.SubCategory, MaxSubCategoryLength));

        // The answer is four booleans fixed by the response schema, so there is no text to check: anything else already failed to parse.
        return RunAsync("ReadUrgency", (provider, token) => provider.ReadUrgencyAsync(cleaned, token), _ => true, cancellationToken);
    }

    public Task<AiResult<IReadOnlyList<string>>> CatchUpAsync(ThreadRequest request, CancellationToken cancellationToken = default)
    {
        var cleaned = CleanThread(request);
        var known = ThreadTexts(cleaned);

        // The lines may only use the placeholders the thread itself had, so a model cannot make one up (such as "[Your name]").
        return RunAsync(
            "CatchUp",
            (provider, token) => provider.CatchUpAsync(cleaned, token),
            lines => lines.Count is >= 1 and <= MaxCatchUpLines
                && lines.All(line => IsSafeText(line, MaxCatchUpLineLength) && AiPlaceholders.OnlyKnown(line, known)),
            cancellationToken);
    }

    public Task<AiResult<string>> DraftReplyAsync(ReplyDraftRequest request, CancellationToken cancellationToken = default)
    {
        var hint = AiText.Clean(request.Hint, MaxHintLength);
        var cleaned = new ReplyDraftRequest(CleanThread(request.Thread), hint.Length == 0 ? null : hint);
        var known = ThreadTexts(cleaned.Thread).Concat(cleaned.Hint is null ? [] : [cleaned.Hint]).ToList();

        return RunAsync(
            "DraftReply",
            (provider, token) => provider.DraftReplyAsync(cleaned, token),
            body => IsSafeText(body, MaxReplyDraftLength) && AiPlaceholders.OnlyKnown(body, known),
            cancellationToken);
    }

    public Task<AiResult<DigestAnswer>> DigestAsync(DigestRequest request, CancellationToken cancellationToken = default)
    {
        // Cleaned again here, so no caller can hand a provider hidden characters or an endless pile of comments. With too few comments
        // none are given at all: a pattern needs several, and a lone comment would be quoted back almost as it was written.
        var comments = request.Comments
            .Select(comment => AiText.Clean(comment, MaxDigestCommentLength))
            .Where(comment => comment.Length > 0)
            .Take(DigestChecks.MaximumComments)
            .ToList();
        var cleaned = request with { Comments = comments.Count >= DigestChecks.MinimumComments ? comments : [] };

        return RunAsync(
            "Digest",
            (provider, token) => provider.DigestAsync(cleaned, token),
            answer => DigestChecks.IsUsable(answer, cleaned, IsSafeText),
            cancellationToken,
            options.Value.DigestTimeoutSeconds);
    }

    public Task<AiResult<AssistantTurn>> AssistAsync(AssistantRequest request, CancellationToken cancellationToken = default)
    {
        // Cleaned again here, so no caller can hand a provider hidden characters or an endless conversation. The last message must be a question.
        var messages = request.Messages
            .Select(message => message with { Text = AiText.Clean(message.Text, message.FromUser ? MaxAssistantQuestionLength : MaxAssistantAnswerLength) })
            .Where(message => message.Text.Length > 0)
            .TakeLast(MaxAssistantMessages)
            .ToList();
        var cleaned = request with { Messages = messages };

        var handles = cleaned.Workspace.Open.Concat(cleaned.Workspace.Resolved).Select(ticket => ticket.Handle).ToHashSet(StringComparer.Ordinal);
        var texts = new[] { AiPrompt.Data(cleaned) };

        return RunAsync(
            "Assistant",
            (provider, token) => provider.AssistAsync(cleaned, token),
            turn => AssistantChecks.IsUsable(turn, handles, texts, cleaned.IsLastRound, IsSafeText),
            cancellationToken,
            options.Value.AssistantTimeoutSeconds);
    }

    public Task<AiResult<AssistantTurn>> AssistRequesterAsync(RequesterAssistRequest request, CancellationToken cancellationToken = default)
    {
        var messages = request.Messages
            .Select(message => message with { Text = AiText.Clean(message.Text, message.FromUser ? MaxAssistantQuestionLength : MaxAssistantAnswerLength) })
            .Where(message => message.Text.Length > 0)
            .TakeLast(MaxAssistantMessages)
            .ToList();
        var cleaned = request with { Messages = messages };

        var handles = cleaned.Tickets.Select(ticket => ticket.Handle).ToHashSet(StringComparer.Ordinal);
        var texts = new[] { AiPrompt.RequesterData(cleaned) };

        return RunAsync(
            "RequesterAssistant",
            (provider, token) => provider.AssistRequesterAsync(cleaned, token),
            turn => AssistantChecks.IsUsable(turn, handles, texts, cleaned.IsLastRound, IsSafeText),
            cancellationToken,
            options.Value.AssistantTimeoutSeconds);
    }

    public Task<AiResult<AdminTurn>> AssistAdminAsync(AdminAssistRequest request, CancellationToken cancellationToken = default)
    {
        var messages = request.Messages
            .Select(message => message with { Text = AiText.Clean(message.Text, message.FromUser ? MaxAssistantQuestionLength : AdminChecks.MaxShownLength) })
            .Where(message => message.Text.Length > 0)
            .TakeLast(MaxAssistantMessages)
            .ToList();
        var cleaned = request with { Messages = messages };

        var data = AiPrompt.AdminData(cleaned);
        var handles = AssistantChecks.HandlesIn(data).ToHashSet(StringComparer.Ordinal);

        return RunAsync(
            "AdminAssistant",
            (provider, token) => provider.AssistAdminAsync(cleaned, token),
            turn => AdminChecks.IsUsable(turn, handles, [data], cleaned.IsLastRound, IsSafeText),
            cancellationToken,
            options.Value.AdminAssistantTimeoutSeconds);
    }

    /// <summary>The thread is cleaned again here, so no caller can hand a provider hidden characters or an endless conversation.</summary>
    private static ThreadRequest CleanThread(ThreadRequest request) => new(
        AiText.Clean(request.Title, 150),
        AiText.Clean(request.Description, 2000),
        AiText.Clean(request.Status, 80),
        AiText.Clean(request.SubCategory, MaxSubCategoryLength),
        request.Messages
            .Select(message => message with { When = AiText.Clean(message.When, 20), Text = AiText.Clean(message.Text, 500) })
            .Where(message => message.Text.Length > 0)
            .TakeLast(MaxThreadMessages)
            .ToList(),
        request.Facts is { } facts
            ? facts with { WaitingOn = AiText.Clean(facts.WaitingOn, 200), ReassignReason = facts.ReassignReason is null ? null : AiText.Clean(facts.ReassignReason, 250) }
            : null);

    private static List<string> ThreadTexts(ThreadRequest thread) =>
        [thread.Title, thread.Description, thread.Facts?.WaitingOn ?? string.Empty, thread.Facts?.ReassignReason ?? string.Empty, .. thread.Messages.Select(message => message.Text)];

    private static bool IsUsableTurn(IntakeTurn turn) =>
        IsSafeText(turn.Reply, MaxReplyLength)
        && IsSafeOptional(turn.Title, MaxDraftTitleLength)
        && IsSafeOptional(turn.Description, MaxDraftDescriptionLength)
        && IsSafeOptional(turn.AssetTag, MaxDraftFieldLength)
        && IsSafeOptional(turn.DeviceType, MaxDraftFieldLength)
        && IsSafeOptional(turn.TargetSystem, MaxDraftFieldLength)
        && IsSafeOptional(turn.VpnStartDate, MaxDraftFieldLength)
        && IsSafeOptional(turn.VpnReason, MaxDraftFieldLength);

    private static bool IsSafeOptional(string? value, int maxLength) =>
        value is null || (value.Length <= maxLength && !ContainsMarkup(value));

    /// <summary>Only the cleaned text and the sub-category go to a provider, nothing else (US-11.1 AC6, AC7).</summary>
    private static AiRequest BuildRequest(string text, string? subCategory) =>
        new(AiText.Clean(text), string.IsNullOrWhiteSpace(subCategory) ? null : AiText.Clean(subCategory, MaxSubCategoryLength));

    private static int LineCount(string value) => value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    private static bool IsSafeText(string? value, int maxLength) =>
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
        CancellationToken cancellationToken,
        int? timeoutSeconds = null)
    {
        var settings = options.Value;
        var seconds = timeoutSeconds ?? settings.TimeoutSeconds;
        var primary = services.GetKeyedService<IAiProvider>(settings.Provider);

        if (primary is null)
        {
            logger.LogWarning("AI provider {Provider} is not registered. Using the fallback for {Operation}.", settings.Provider, operation);
            return await FallbackAsync(call, cancellationToken);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));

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
                seconds,
                operation);
        }
        catch (AiProviderException exception)
        {
            // The message of this exception type is written by the adapter and never holds the text or the key.
            logger.LogWarning(
                "AI provider {Provider} failed for {Operation}: {Reason} Using the fallback.",
                settings.Provider,
                operation,
                exception.Message);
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
