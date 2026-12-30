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

/// <summary>
/// What a provider is told about one candidate for an assignment: numbers only. The label is "Candidate A", never a name, and
/// nothing a person wrote is in it.
/// </summary>
public sealed record AssigneeFacts(string Label, int OpenRequests, int OverdueRequests, int ResolvedSimilar, double? AverageRating, bool IsRecommended);

/// <summary>The numbers for the top candidates, the name of the sub-category and the length in days of the "similar requests" window.</summary>
public sealed record AssigneeExplainRequest(string SubCategory, int Days, IReadOnlyList<AssigneeFacts> Candidates);

/// <summary>What a provider reads to judge how urgent a request sounds: its redacted text and the name of the sub-category.</summary>
public sealed record UrgencyRequest(string Text, string SubCategory);

/// <summary>
/// What the text says about urgency, as four yes/no answers and nothing else. A provider never picks a priority: the help desk's
/// own rules turn these answers into a recommendation, so the worst a hostile text can do is flip one of four switches.
/// </summary>
public sealed record UrgencyCues(bool BlocksWork, bool AffectsMany, bool HasDeadline, bool HasWorkaround);

/// <summary>Who wrote a message on a request. An internal note is for support staff only.</summary>
public enum ThreadVoice
{
    Requester,
    Support,
    InternalNote,
}

/// <summary>One message of a request's conversation. When is a date and time in UTC; the text is already redacted. About says what it went with (see <see cref="AiWords"/>).</summary>
public sealed record ThreadMessage(ThreadVoice Voice, string When, string Text, string? About = null);

/// <summary>A request and its conversation as a model sees them: redacted, oldest message first, with what the code worked out about it.</summary>
public sealed record ThreadRequest(string Title, string Description, string Status, string SubCategory, IReadOnlyList<ThreadMessage> Messages, ThreadFacts? Facts = null);

/// <summary>A conversation to answer, and what the member of staff wants the reply to say (redacted, may be empty).</summary>
public sealed record ReplyDraftRequest(ThreadRequest Thread, string? Hint);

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

    /// <summary>One sentence per candidate, in the order given, saying why that person suits the request. It cannot change the order.</summary>
    Task<IReadOnlyList<string>> ExplainAssigneeChoiceAsync(AssigneeExplainRequest request, CancellationToken cancellationToken);

    /// <summary>Whether the text says the work is blocked, that many people are affected, that there is a deadline or that a workaround exists.</summary>
    Task<UrgencyCues> ReadUrgencyAsync(UrgencyRequest request, CancellationToken cancellationToken);

    /// <summary>Up to three short lines that bring a member of staff up to date on a request's conversation.</summary>
    Task<IReadOnlyList<string>> CatchUpAsync(ThreadRequest request, CancellationToken cancellationToken);

    /// <summary>The body of a public reply to the Requester: no greeting and no sign-off, which the caller adds.</summary>
    Task<string> DraftReplyAsync(ReplyDraftRequest request, CancellationToken cancellationToken);

    /// <summary>A written reading of the numbers (and the comments) of the last days, for the Admin. It cannot add a number.</summary>
    Task<DigestAnswer> DigestAsync(DigestRequest request, CancellationToken cancellationToken);

    /// <summary>The next turn of the Assignee's assistant: an answer about their queue, or a request for more detail. It can only talk about requests it was given.</summary>
    Task<AssistantTurn> AssistAsync(AssistantRequest request, CancellationToken cancellationToken);

    /// <summary>The next turn of the Requester's assistant: an answer about their own requests, or a request for more detail. It can only talk about requests it was given.</summary>
    Task<AssistantTurn> AssistRequesterAsync(RequesterAssistRequest request, CancellationToken cancellationToken);

    /// <summary>The next turn of the Admin's assistant: an answer about the whole help desk, or a request to look at more. It can only talk about what it was given.</summary>
    Task<AdminTurn> AssistAdminAsync(AdminAssistRequest request, CancellationToken cancellationToken);
}

/// <summary>What the rest of the application uses. It never throws because of the provider.</summary>
public interface IAiService
{
    Task<AiResult<string>> SummarizeAsync(string text, int maxLines, string? subCategory = null, CancellationToken cancellationToken = default);

    Task<AiResult<ReasonCheck>> CheckReasonAsync(string reason, string? subCategory = null, CancellationToken cancellationToken = default);

    Task<AiResult<IntakeTurn>> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<IReadOnlyList<string>>> ExplainAssigneeChoiceAsync(AssigneeExplainRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<UrgencyCues>> ReadUrgencyAsync(UrgencyRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<IReadOnlyList<string>>> CatchUpAsync(ThreadRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<string>> DraftReplyAsync(ReplyDraftRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<DigestAnswer>> DigestAsync(DigestRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<AssistantTurn>> AssistAsync(AssistantRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<AssistantTurn>> AssistRequesterAsync(RequesterAssistRequest request, CancellationToken cancellationToken = default);

    Task<AiResult<AdminTurn>> AssistAdminAsync(AdminAssistRequest request, CancellationToken cancellationToken = default);
}
