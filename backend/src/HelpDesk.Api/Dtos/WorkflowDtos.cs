using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

/// <summary>
/// Moves a request to another status. A hold reason goes with Blocked / Waiting. The comment is the resolution
/// (required for Resolved) or the question to the Requester (required for an Information hold).
/// RowVersion is the value the screen last loaded; if the request changed since, the answer is 409.
/// </summary>
public sealed record ChangeStatusDto(RequestStatus ToStatus, HoldReason? HoldReason, string? Comment, string? RowVersion);

public sealed record ReopenRequestDto(string Reason, string? RowVersion);

/// <summary>The Requester rates the resolution of their own request, 1 to 5, with an optional comment.</summary>
public sealed record RateRequestDto(int Score, string? Comment);

/// <summary>A rating as the people who can see it get it.</summary>
public sealed record RatingDto(int Score, string? Comment, DateTimeOffset RatedAt);

/// <summary>
/// A new priority and why. SuggestionInteractionId is sent only when the priority is the one the suggestion recommended, so the use
/// of the suggestion can be counted. It never changes what is allowed.
/// </summary>
public sealed record ChangePriorityDto(Priority Priority, string Reason, string? RowVersion, long? SuggestionInteractionId = null);

/// <summary>An Admin gives the request to this Assignee (US-8.4).</summary>
/// <summary>
/// An Admin gives the request to this Assignee (US-8.4). SuggestionInteractionId is sent only when the Assignee is the one the
/// suggestion picked, so the use of the suggestion can be counted. It never changes who is assigned.
/// </summary>
public sealed record AssignRequestDto(int AssigneeId, string? RowVersion, long? SuggestionInteractionId = null);

/// <summary>Why an Assignee wants a request to go to someone else, or an Admin's answer when it stays where it is.</summary>
public sealed record ReassignAskDto(string Reason, string? RowVersion);

public sealed record WithdrawReassignAskDto(string? RowVersion);

/// <summary>The question an Admin still has to decide. Only support staff get it.</summary>
public sealed record PendingReassignAskDto(string AskedByName, string Reason, DateTimeOffset AskedAt);

/// <summary>
/// A comment. DraftInteractionId is sent only when a public reply was started from an AI draft, so the use of the draft can be
/// counted. It never changes who can see the comment or what is saved.
/// </summary>
public sealed record AddCommentDto(string Body, bool IsInternal, long? DraftInteractionId = null);

public sealed record CommentDto(
    int Id,
    int AuthorId,
    string AuthorName,
    string AuthorRole,
    string Body,
    bool IsInternal,
    DateTimeOffset CreatedAt,
    CommentKind Kind,
    HoldReason? HoldReason);
