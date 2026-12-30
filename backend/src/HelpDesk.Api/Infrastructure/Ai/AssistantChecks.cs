using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// What a model's turn must satisfy before anyone sees it. The model may only talk about requests it was given: a handle it was not
/// given, a reference it made up or a bracketed token it never saw makes the answer unusable, and the basic answer takes its place.
/// </summary>
public static partial class AssistantChecks
{
    /// <summary>
    /// Puts the items of a list on lines of their own when a model wrote them after each other on one line ("... - [REQ_1] a - [REQ_2] b").
    /// One dash before a request is only a dash, so nothing changes below two, or when the answer already has a list.
    /// </summary>
    public static string BreakList(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Contains("\n- ", StringComparison.Ordinal) || InlineItem().Count(answer) < 2 ? answer : InlineItem().Replace(answer, "\n- ");
    }

    [GeneratedRegex(@"[ ]+- (?=\[REQ_\d{1,3}\])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex InlineItem();

    public const int MaxAnswerLength = 2500;
    public const int MaxReferences = 8;
    public const int MaxThreads = 3;
    public const int MaxResolvedDays = 90;

    /// <param name="handles">The handles of the requests the model was given, such as <c>[REQ_3]</c>.</param>
    /// <param name="promptTexts">Everything the model read, so a placeholder in the answer must be one it was given.</param>
    /// <param name="isSafeText">The service's check for length and markup.</param>
    public static bool IsUsable(
        AssistantTurn turn,
        IReadOnlySet<string> handles,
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
            // Asking for more is allowed once, and only for something the code can give.
            var asksForThreads = turn.NeedThreads.Count is > 0 and <= MaxThreads && turn.NeedThreads.All(handles.Contains);
            var asksForResolved = turn.NeedResolvedDays is > 0 and <= MaxResolvedDays;
            return !isLastRound && (asksForThreads || asksForResolved) && (turn.NeedThreads.Count == 0 || asksForThreads);
        }

        if (!isSafeText(turn.Answer, MaxAnswerLength))
        {
            return false;
        }

        var inAnswer = Handle().Matches(turn.Answer).Select(match => match.Value).ToList();
        return turn.References.Count <= MaxReferences
            && turn.References.All(handles.Contains)
            && inAnswer.All(handles.Contains)
            && !Reference().IsMatch(turn.Answer)
            && AiPlaceholders.OnlyKnown(turn.Answer, promptTexts);
    }

    /// <summary>
    /// A model may write a token without its brackets or in lower case (<c>REQ_3</c>). That is the same token, so it is put in the one form
    /// the checks know. Anything that does not look like a token is left alone and then fails the checks.
    /// </summary>
    public static string NormaliseHandle(string value)
    {
        var trimmed = value.Trim().Trim('[', ']').Trim();
        return Bare().IsMatch(trimmed) ? $"[{trimmed.ToUpperInvariant()}]" : value;
    }

    /// <summary>The handles that appear in a text, in order and without repeats.</summary>
    public static IReadOnlyList<string> HandlesIn(string text) =>
        Handle().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal).ToList();

    [GeneratedRegex(@"^REQ_\d{1,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Bare();

    [GeneratedRegex(@"\[REQ_\d{1,3}\]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Handle();

    // A real reference such as IT-000123 never reaches a model, so one in an answer was made up.
    [GeneratedRegex(@"\b[A-Za-z]{2,5}-\d{4,}\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Reference();
}
