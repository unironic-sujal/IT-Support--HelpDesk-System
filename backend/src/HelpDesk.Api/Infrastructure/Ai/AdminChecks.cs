using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// What a model's turn must satisfy before anyone sees it. The model may only talk about requests and people it was given: a token it was
/// not given, a made-up reference or a bracketed word it never saw makes the answer unusable, and the basic answer takes its place. A link
/// is not checked here: a link that does not pass is simply left out when the answer is finished.
/// </summary>
public static partial class AdminChecks
{
    /// <summary>What a model may write. Names and references are put back after it, which makes the text longer, so this stays well under <see cref="MaxShownLength"/>.</summary>
    public const int MaxAnswerLength = 2000;

    /// <summary>The most one answer can hold once names and references are back in it: what the chat accepts for a message of the assistant. A longer text is cut.</summary>
    public const int MaxShownLength = 2500;

    public const int MaxReferences = 8;

    /// <param name="requestHandles">The tokens of the requests the model was given, such as <c>[REQ_3]</c>.</param>
    /// <param name="promptTexts">Everything the model read, so a placeholder in the answer must be one it was given.</param>
    /// <param name="isSafeText">The service's check for length and markup.</param>
    public static bool IsUsable(
        AdminTurn turn,
        IReadOnlySet<string> requestHandles,
        IEnumerable<string> promptTexts,
        bool isLastRound,
        Func<string?, int, bool> isSafeText)
    {
        // An off-topic turn is answered by the help desk's own refusal, so nothing the model wrote is ever shown.
        if (!turn.OnTopic)
        {
            return true;
        }

        if (turn.Answer is null)
        {
            // Looking again is allowed until the last round, and only with looks the code has.
            return !isLastRound
                && turn.Tools.Count is > 0 and <= AdminTools.MaxLooksPerRound
                && turn.Tools.All(AdminTools.IsWellFormed);
        }

        if (!isSafeText(turn.Answer, MaxAnswerLength))
        {
            return false;
        }

        return turn.References.Count <= MaxReferences
            && turn.References.All(requestHandles.Contains)
            && AssistantChecks.HandlesIn(turn.Answer).All(requestHandles.Contains)
            && !Reference().IsMatch(turn.Answer)
            && AiPlaceholders.OnlyKnown(turn.Answer, promptTexts);
    }

    // A real reference such as IT-000123 never reaches a model, so one in an answer was made up.
    [GeneratedRegex(@"\b[A-Za-z]{2,5}-\d{4,}\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Reference();
}
