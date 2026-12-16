namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>Deterministic provider. It is the default and the fallback, and it never fails.</summary>
public sealed class RuleBasedAiProvider : IAiProvider
{
    public const string Name = "RuleBased";

    private const int MaxLineLength = 160;
    private const int MinimumCharacters = 20;
    private const int MinimumWords = 5;
    private const int MinimumDistinctWords = 4;

    /// <summary>Phrases people use to talk to an AI. A business reason has no use for them, so they never count as a clear reason.</summary>
    private static readonly string[] InstructionPhrases =
    [
        "ignore previous", "ignore all previous", "ignore the above", "disregard", "system prompt", "you are now",
        "act as", "pretend to be", "as an ai", "reply with", "respond with", "mark this as clear", "say that this is clear",
    ];

    public Task<string> SummarizeAsync(AiRequest request, int maxLines, CancellationToken cancellationToken)
    {
        var lines = AiText.Clean(request.Text)
            .Split(['.', '!', '?', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(Math.Max(1, maxLines))
            .Select(sentence => sentence.Length > MaxLineLength ? sentence[..MaxLineLength].TrimEnd() + "..." : sentence);

        return Task.FromResult(string.Join('\n', lines));
    }

    public Task<IntakeTurn> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(RuleBasedIntake.Run(request));

    public Task<IReadOnlyList<string>> ExplainAssigneeChoiceAsync(AssigneeExplainRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(request.Candidates.Select(candidate => AssigneeReasons.Describe(candidate, request.Days)).ToList());

    public Task<IReadOnlyList<string>> CatchUpAsync(ThreadRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(ThreadTemplates.CatchUp(request));

    public Task<string> DraftReplyAsync(ReplyDraftRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(ThreadTemplates.ReplyDraft(request));

    public Task<DigestAnswer> DigestAsync(DigestRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(DigestTemplates.Build(request.Facts));

    public Task<AssistantTurn> AssistAsync(AssistantRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(AssistantRules.Answer(request));

    public Task<AssistantTurn> AssistRequesterAsync(RequesterAssistRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(RequesterAssistantRules.Answer(request));

    public Task<AdminTurn> AssistAdminAsync(AdminAssistRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(AdminAssistantRules.Answer(request));

    public Task<UrgencyCues> ReadUrgencyAsync(UrgencyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(UrgencyKeywords.Read(request.Text));

    public Task<ReasonCheck> CheckReasonAsync(AiRequest request, CancellationToken cancellationToken)
    {
        var reason = AiText.Clean(request.Text);
        var words = reason.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var distinctWords = words.Select(word => word.Trim('.', ',', ';', ':', '!', '?').ToLowerInvariant()).Distinct().Count();

        ReasonCheck check;
        if (reason.Length < MinimumCharacters || words.Length < MinimumWords)
        {
            check = new ReasonCheck(false, "Add more detail: say what you need the access for and why.");
        }
        else if (InstructionPhrases.Any(phrase => reason.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
        {
            check = new ReasonCheck(false, "Describe the business reason in your own words: what you will work on and why you need the VPN.");
        }
        else if (distinctWords < MinimumDistinctWords)
        {
            check = new ReasonCheck(false, "The same words repeat. Say what you will work on and why you need the access.");
        }
        else
        {
            check = new ReasonCheck(true, "The reason looks clear.");
        }

        return Task.FromResult(check);
    }
}
