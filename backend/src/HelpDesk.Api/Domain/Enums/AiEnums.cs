namespace HelpDesk.Api.Domain.Enums;

/// <summary>Which AI help was used. Stored as a number, with a check constraint, like the other enums.</summary>
public enum AiInteractionKind
{
    /// <summary>The Requester described a problem to the assistant and got a draft request.</summary>
    Intake = 1,

    /// <summary>An Admin was shown a suggested Assignee.</summary>
    AssigneeSuggestion = 2,

    /// <summary>An Assignee or Admin was shown a suggested priority for a request.</summary>
    PrioritySuggestion = 3,

    /// <summary>An Assignee or Admin asked for a short summary of the conversation on a request.</summary>
    CatchUp = 4,

    /// <summary>An Assignee or Admin asked for a draft of a public reply.</summary>
    ReplyDraft = 5,

    /// <summary>An Admin asked for the digest of the last days.</summary>
    Digest = 6,

    /// <summary>An Assignee asked their assistant a question about their own queue.</summary>
    Assistant = 7,
}

public enum AiInteractionOutcome
{
    /// <summary>The help was shown: the draft, or the suggestion.</summary>
    Shown = 1,

    /// <summary>The person went on with it: the request was raised from the draft, or the suggested Assignee was assigned.</summary>
    Used = 2,
}
