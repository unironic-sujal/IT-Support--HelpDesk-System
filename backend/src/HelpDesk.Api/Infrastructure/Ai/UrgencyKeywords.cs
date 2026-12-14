using System.Text;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The rule-based reading of how urgent a request sounds (the answer without a model, and when a model's answer cannot be used).
/// It looks for whole phrases in lower-case text, so "demo" does not match "demonstrate". It only says what the text states: a
/// phrase that is not there means false, and the help desk's own rules decide what that means for the priority.
/// </summary>
public static class UrgencyKeywords
{
    private static readonly string[] BlocksWork =
    [
        "cannot work", "can not work", "cant work", "unable to work", "cannot do my work", "cant do my work", "cannot do my job",
        "cant do my job", "cannot do anything", "cant do anything", "completely blocked", "totally blocked", "i am blocked",
        "im blocked", "blocking my work", "blocks my work", "stopped my work", "no way to work",
    ];

    private static readonly string[] AffectsMany =
    [
        "everyone", "everybody", "whole team", "entire team", "my team", "our team", "all of us", "all users", "all staff",
        "all employees", "several people", "many people", "multiple people", "multiple users", "whole office", "entire office",
        "whole department", "entire department", "whole floor", "my colleagues", "colleagues are", "other people",
    ];

    private static readonly string[] HasDeadline =
    [
        "deadline", "due today", "due tomorrow", "by tomorrow", "by tonight", "by end of day", "by eod", "this afternoon",
        "client meeting", "board meeting", "presentation", "demo", "go live", "go-live", "launch", "audit",
    ];

    private static readonly string[] HasWorkaround =
    [
        "workaround", "work around", "not urgent", "no rush", "no hurry", "low priority", "when you have time", "whenever you can",
        "when you get a chance", "in the meantime", "using my phone", "can use my phone", "using another", "another laptop", "spare laptop",
    ];

    public static UrgencyCues Read(string? text)
    {
        var padded = Normalise(text);
        return new UrgencyCues(
            Contains(padded, BlocksWork),
            Contains(padded, AffectsMany),
            Contains(padded, HasDeadline),
            Contains(padded, HasWorkaround));
    }

    private static bool Contains(string padded, string[] phrases) =>
        padded.Length > 0 && phrases.Any(phrase => padded.Contains($" {Normalise(phrase).Trim()} ", StringComparison.Ordinal));

    /// <summary>Lower case, apostrophes dropped, anything else that is not a letter or digit turned into one space, padded with spaces at both ends.</summary>
    private static string Normalise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length + 2).Append(' ');
        foreach (var character in text.ToLowerInvariant())
        {
            if (character is '\'' or '’')
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (builder[^1] != ' ')
            {
                builder.Append(' ');
            }
        }

        if (builder[^1] != ' ')
        {
            builder.Append(' ');
        }

        return builder.ToString();
    }
}
