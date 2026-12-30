namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>Small text helpers shared by the interviewer and the service that checks its drafts.</summary>
public static class IntakeText
{
    private const int MinimumTitleLength = 5;

    /// <summary>
    /// The first sentence of what a person wrote, as a title: cut at the first full stop, question mark or line break, begun with a
    /// capital letter and no longer than the limit. A very short first sentence is replaced by the start of the whole text.
    /// </summary>
    public static string FirstSentence(string? text, int maximumLength)
    {
        var cleaned = AiText.Clean(text, 2000);
        if (cleaned.Length == 0)
        {
            return string.Empty;
        }

        var end = cleaned.IndexOfAny(['.', '!', '?', '\n']);
        var sentence = (end > 0 ? cleaned[..end] : cleaned).Trim();
        if (sentence.Length < MinimumTitleLength)
        {
            sentence = cleaned.Replace('\n', ' ');
        }

        if (sentence.Length > maximumLength)
        {
            sentence = sentence[..maximumLength].TrimEnd();
        }

        return char.ToUpperInvariant(sentence[0]) + sentence[1..];
    }

    /// <summary>Said once the draft for a forgotten password is ready: the password of this help desk has a quicker way than a request.</summary>
    public const string OwnPasswordHint =
        "If it is the password of this help desk, you do not need a request: sign out and use \"Forgot your password?\" on the sign-in page.";
}
