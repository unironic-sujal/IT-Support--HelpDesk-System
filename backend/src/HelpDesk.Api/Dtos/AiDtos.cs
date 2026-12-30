using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

/// <summary>The VPN reason a Requester wants checked, and the sub-category it is for (US-11.3).</summary>
public sealed record CheckReasonDto(string Reason, int SubCategoryId);

/// <summary>
/// The answer to a reason check. Available is false when the AI could not answer (AC3), and then no result is shown.
/// The result is advice only and is always labelled as an AI suggestion (US-11.1 AC8).
/// </summary>
public sealed record ReasonCheckDto(bool Available, bool? IsClear, string? Tip, string Label);

/// <summary>One message of the chat. Role is "user" or "assistant".</summary>
public sealed record IntakeMessageDto(string Role, string Text);

/// <summary>
/// The conversation so far, sent again with every turn (the server keeps nothing between turns). InteractionId is the id the
/// last answer gave, so a draft that is shown again is counted once.
/// </summary>
public sealed record IntakeDto(IReadOnlyList<IntakeMessageDto> Messages, long? InteractionId = null);

/// <summary>
/// The request as the assistant has put it together so far. Every value has been checked against the sub-category's rules, and
/// anything that did not pass is empty. The Requester reviews it in the normal form, so it is never saved from here.
/// </summary>
public sealed record IntakeDraftDto(
    int? SubCategoryId,
    string? SubCategoryName,
    string? Title,
    string? Description,
    string? AssetTag,
    DeviceType? DeviceType,
    string? TargetSystem,
    DateOnly? VpnStartDate,
    int? VpnDurationMonths,
    string? VpnReason);

/// <summary>A detail the request still needs. Field is the name of the form control, Label is what to show.</summary>
public sealed record IntakeMissingDto(string Field, string Label);

/// <summary>
/// The assistant's next message and the draft. Ready is decided by the code from the catalog's rules and means the form will
/// accept the draft. Source is "ai" or "basic" (the rule-based assistant), and Label says so in words (US-11.1 AC8).
/// </summary>
public sealed record IntakeAnswerDto(
    string Reply,
    bool Ready,
    IReadOnlyList<IntakeMissingDto> Missing,
    IntakeDraftDto Draft,
    string Source,
    string Label,
    long? InteractionId);

/// <summary>
/// The priority the help desk's rules recommend for a request. Recommended is null when nothing in the request suggests a change
/// (and then Reasons is empty, Source and Label are null and nothing was counted). Reasons are plain sentences made by the code from the
/// answers; no text of the model reaches the screen. InteractionId is sent back when the recommended priority is applied.
/// </summary>
public sealed record PrioritySuggestionDto(
    Priority Current,
    Priority? Recommended,
    IReadOnlyList<string> Reasons,
    string? Source,
    string? Label,
    long? InteractionId,
    string? Note);

/// <summary>
/// A short summary of a request's conversation for a member of staff: up to three plain lines. MessageCount is how many messages
/// it is based on (the last 30 at most). Source is "ai" or "basic" and Label says so.
/// </summary>
public sealed record CatchUpDto(IReadOnlyList<string> Lines, int MessageCount, string Source, string Label, long InteractionId);

/// <summary>What the member of staff wants the reply to say, in a few words. Optional.</summary>
public sealed record ReplyDraftDto(string? Hint);

/// <summary>
/// A draft of a public reply, ready for the member of staff to read and change: a greeting, a body and a sign-off. Nothing is
/// sent. InteractionId is sent back when the reply is posted, so the use of the draft can be counted.
/// </summary>
public sealed record ReplyDraftAnswerDto(string Text, string Source, string Label, long InteractionId);

/// <summary>Which AI features are switched on, so the screens only offer the ones that work.</summary>
public sealed record AiFeaturesDto(bool Intake, bool AssigneeSuggestion, bool Workbench, bool Digest, bool Assistant, bool RequesterAssistant, bool AdminAssistant);

/// <summary>
/// One Assignee as the suggestion ranks them. Rank 1 is the best fit. IsRecommended marks the pick: only an available Assignee who
/// is linked to the sub-category and does not already hold the request can be picked. Reason is a sentence made from the numbers,
/// given for the first few candidates only. AverageRating is null until there are enough ratings to mean something. HandedBack is true for
/// someone who asked to have this request taken off them and did: they are never picked for it again, and can still be chosen.
/// </summary>
public sealed record AssigneeSuggestionDto(
    int AssigneeId,
    string FullName,
    int Rank,
    bool IsRecommended,
    bool IsCurrent,
    bool IsAvailable,
    bool LinkedToSubCategory,
    int OpenRequests,
    int OverdueRequests,
    int ResolvedSimilar,
    int RatingCount,
    double? AverageRating,
    string? Reason,
    bool HandedBack = false);

/// <summary>
/// The ranking for one request. The order and the pick are decided by the code from workload, overdue work, similar requests
/// resolved and ratings; the AI only words the reasons. Source is "ai" or "basic", and Label says so (US-11.1 AC8).
/// InteractionId is sent back when the Admin assigns the pick, so its use can be counted.
/// </summary>
public sealed record AssigneeSuggestionsDto(
    IReadOnlyList<AssigneeSuggestionDto> Candidates,
    int? RecommendedAssigneeId,
    string Source,
    string Label,
    long? InteractionId,
    int WindowDays,
    string? Note);

/// <summary>One message of the assistant chat. FromUser is true for what the Assignee wrote.</summary>
public sealed record AssistantMessageDto(bool FromUser, string Text);

/// <summary>
/// The chat so far, sent again with every question (the server keeps nothing between turns), and the Assignee's offset from UTC in
/// minutes, so "today" means their day. The last message is the question.
/// </summary>
public sealed record AssistantAskDto(IReadOnlyList<AssistantMessageDto> Messages, int UtcOffsetMinutes = 0);

/// <summary>
/// Where an answer of the Admin's assistant sends the Admin: a label, the path of the screen and what narrows it, ready for the router.
/// The code built it from fixed screens and values, never from text a model wrote.
/// </summary>
public sealed record AdminLinkDto(string Label, string Path, IReadOnlyDictionary<string, string> Query);

/// <summary>
/// The Admin assistant's answer: the same as everyone's, and the screens worth opening and what was looked at to answer (for example
/// "overdue requests, workload of the Assignees"), so the Admin can see where the answer came from.
/// </summary>
public sealed record AdminAssistantAnswerDto(
    string Text,
    IReadOnlyList<AssistantRequestCardDto> Requests,
    IReadOnlyList<AdminLinkDto> Links,
    IReadOnlyList<string> Checked,
    string Source,
    string Label,
    bool OnTopic);

/// <summary>One thing the help desk's own rules found that needs the Admin's attention. Severity is "high", "medium" or "info".</summary>
public sealed record AdminAttentionDto(string Severity, string Text, AdminLinkDto? Link);

/// <summary>A request an answer is about, as the help desk has it (never as the model wrote it), so a card can be shown and opened.</summary>
public sealed record AssistantRequestCardDto(int Id, string Reference, string Title, string Status, string Priority, string Sla, string DueText);

/// <summary>
/// The assistant's answer: plain text and the requests it is about. Source is "ai" or "basic" and Label says so. OnTopic is false when the
/// question was not about the help desk, and then Text is the help desk's own short refusal.
/// </summary>
public sealed record AssistantAnswerDto(
    string Text,
    IReadOnlyList<AssistantRequestCardDto> Requests,
    string Source,
    string Label,
    bool OnTopic,
    bool SuggestNewRequest = false);
