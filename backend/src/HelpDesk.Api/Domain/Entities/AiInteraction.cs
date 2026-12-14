using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// A record that AI help was shown to someone and whether they went on with it. It exists only to tell the Admins how often
/// the help is used. It never holds what was typed, what the AI answered, a name or a key.
/// </summary>
public class AiInteraction
{
    public long Id { get; set; }

    public AiInteractionKind Kind { get; set; }

    /// <summary>Who was shown the help: the Requester for an intake draft, the Admin for a suggestion.</summary>
    public int UserId { get; set; }

    public ApplicationUser? User { get; set; }

    /// <summary>The request the help led to (the one raised from a draft) or is about (the one a suggestion was for).</summary>
    public int? RequestId { get; set; }

    public Request? Request { get; set; }

    /// <summary>The provider that answered, such as <c>Gemini</c> or <c>RuleBased</c>.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>True when the rule-based fallback answered instead of the model.</summary>
    public bool IsFallback { get; set; }

    public AiInteractionOutcome Outcome { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the outcome last changed, for example when the draft became a request.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
}
