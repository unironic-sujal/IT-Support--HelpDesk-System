using System.Text;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The rule-based reading of how urgent a request sounds (the answer without a model, and when a model's answer cannot be used).
/// It looks for whole phrases in lower-case text, so "demo" does not match "demonstrate". It only says what the text states: a
/// phrase that is not there means false, and the help desk's own rules decide what that means for the priority. A phrase that is denied
/// ("not everyone", "no deadline") does not count, and a later message that says it works again takes back what was said before it.
/// </summary>
public static class UrgencyKeywords
{
    /// <summary>How each later message from the Requester starts in the text to read. The oldest comes first.</summary>
    public const string LaterMessage = "Later message from the requester";

    /// <summary>Said in a later message, these take back everything before them.</summary>
    private static readonly string[] Withdrawn =
    [
        "works again", "working again", "work again", "back to normal", "works now", "working now", "fixed now", "solved now",
        "sorted now", "it is fixed", "its fixed", "is resolved now", "problem is gone", "problem has gone", "no longer blocked",
        "no longer affected", "no longer urgent", "not urgent any more", "not urgent anymore",
    ];

    /// <summary>Said in a later message, these take back that many people were affected.</summary>
    private static readonly string[] OnlyOne = ["only me", "just me", "only affects me", "only my laptop", "only my computer"];

    /// <summary>A phrase that comes right after one of these is denied, or only wished for ("not everyone", "until it works again").</summary>
    private static readonly HashSet<string> Denials =
    [
        "not", "no", "never", "without", "cannot", "cant", "isnt", "arent", "wasnt", "doesnt", "dont", "didnt", "havent", "hasnt", "wont",
    ];

    private static readonly HashSet<string> Wishes = ["until", "till", "unless", "if", "once", "when", "get", "make", "need", "needs", "want", "must", "should", "will", "before", "stopped", "stops", "nothing", "nobody"];

    /// <summary>Words that may stand between a denial and what it denies ("not the whole team", "do not have a spare laptop").</summary>
    private static readonly HashSet<string> Fillers = ["a", "an", "the", "my", "our", "any", "have", "got", "really", "even", "it", "is", "to", "be", "yet", "this", "them", "affect", "affects", "affecting"];

    private const int MostFillers = 3;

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
        "nobody can", "no one can", "nobody in the", "no one in the",
    ];

    private static readonly string[] HasDeadline =
    [
        "deadline", "due today", "due tomorrow", "by tomorrow", "by tonight", "by end of day", "by eod", "this afternoon",
        "client meeting", "board meeting", "presentation", "demo", "go live", "go-live", "launch date", "launch day",
        "product launch", "our launch", "audit",
    ];

    private static readonly string[] HasWorkaround =
    [
        "workaround", "work around", "not urgent", "isnt urgent", "not that urgent", "not very urgent", "no longer urgent", "no rush", "no hurry", "low priority", "when you have time", "whenever you can",
        "when you get a chance", "in the meantime", "using my phone", "can use my phone", "using another", "another laptop", "spare laptop",
    ];

    public static UrgencyCues Read(string? text)
    {
        var cues = new UrgencyCues(false, false, false, false);
        foreach (var line in (text ?? string.Empty).Split('\n'))
        {
            var isLater = line.StartsWith(LaterMessage, StringComparison.Ordinal);

            // Clause by clause, so a "not" only denies what is said in its own part of the sentence.
            foreach (var clause in line.Split(['.', '!', '?', ';', ':', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                var padded = Normalise(clause);
                if (isLater && Contains(padded, Withdrawn, Wishes))
                {
                    // "It works again for everyone" is no sign of urgency either, so the rest of the clause only counts when it is calm.
                    cues = new UrgencyCues(false, false, false, Contains(padded, HasWorkaround));
                    continue;
                }

                if (isLater && Contains(padded, OnlyOne))
                {
                    cues = cues with { AffectsMany = false };
                }

                cues = new UrgencyCues(
                    cues.BlocksWork || Contains(padded, BlocksWork),
                    cues.AffectsMany || Contains(padded, AffectsMany),
                    cues.HasDeadline || Contains(padded, HasDeadline),
                    cues.HasWorkaround || Contains(padded, HasWorkaround));
            }
        }

        return cues;
    }

    private static bool Contains(string padded, string[] phrases, HashSet<string>? alsoDeniedBy = null) =>
        padded.Length > 0 && phrases.Any(phrase => IsSaid(padded, $" {Normalise(phrase).Trim()} ", alsoDeniedBy));

    /// <summary>True when the phrase is there at least once without a denial in front of it.</summary>
    private static bool IsSaid(string padded, string phrase, HashSet<string>? alsoDeniedBy)
    {
        for (var at = padded.IndexOf(phrase, StringComparison.Ordinal); at >= 0; at = padded.IndexOf(phrase, at + 1, StringComparison.Ordinal))
        {
            var before = padded[..at].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var index = before.Length - 1;
            for (var skipped = 0; index >= 0 && skipped < MostFillers && Fillers.Contains(before[index]); skipped++)
            {
                index--;
            }

            if (index < 0 || !(Denials.Contains(before[index]) || alsoDeniedBy?.Contains(before[index]) == true))
            {
                return true;
            }
        }

        return false;
    }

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
