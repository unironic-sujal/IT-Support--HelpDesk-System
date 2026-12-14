using System.Globalization;
using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The sentence that says why a person is suggested. The rule-based wording is built from the numbers alone, and the numbers a
/// model may use are the same ones: a sentence from a model that mentions any other number is thrown away.
/// </summary>
public static partial class AssigneeReasons
{
    public const int MaxLength = 200;

    /// <summary>A plain sentence made only of the numbers (the wording used without a model, and when a model's answer cannot be used).</summary>
    public static string Describe(AssigneeFacts facts, int days)
    {
        var parts = new List<string>
        {
            facts.OpenRequests switch
            {
                0 => "no open requests",
                1 => "1 open request",
                _ => $"{Number(facts.OpenRequests)} open requests",
            },
        };

        if (facts.OverdueRequests > 0)
        {
            parts.Add($"{Number(facts.OverdueRequests)} overdue");
        }

        if (facts.ResolvedSimilar > 0)
        {
            parts.Add($"{Number(facts.ResolvedSimilar)} similar {(facts.ResolvedSimilar == 1 ? "request" : "requests")} resolved in {Number(days)} days");
        }

        if (facts.AverageRating is { } rating)
        {
            parts.Add($"rated {Rating(rating)} on average");
        }

        var sentence = string.Join(", ", parts);
        return char.ToUpperInvariant(sentence[0]) + sentence[1..] + ".";
    }

    /// <summary>True when every number in the sentence is one of the facts (or the length of the window). Words for numbers are not numbers here.</summary>
    public static bool UsesOnlyGivenNumbers(string sentence, AssigneeFacts facts, int days)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            Number(facts.OpenRequests),
            Number(facts.OverdueRequests),
            Number(facts.ResolvedSimilar),
            Number(days),
        };

        if (facts.AverageRating is { } rating)
        {
            allowed.Add(Rating(rating));
        }

        return NumberPattern().Matches(sentence).All(match => allowed.Contains(match.Value));
    }

    public static string Rating(double rating) => rating.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex NumberPattern();
}
