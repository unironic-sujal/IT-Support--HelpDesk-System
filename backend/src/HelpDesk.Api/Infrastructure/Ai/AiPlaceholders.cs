using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// Checks the placeholders in what a model wrote. Private details go to a model as <c>[EMAIL_1]</c> and the like, and the same
/// ones are put back afterwards, so a bracketed token the model was never given (<c>[Your name]</c>, <c>[EMAIL_7]</c>) would end up on
/// screen as it is. Text that has one is not used.
/// </summary>
public static partial class AiPlaceholders
{
    /// <summary>True when every bracketed token in the output also appears in at least one of the inputs.</summary>
    public static bool OnlyKnown(string output, IEnumerable<string> inputs)
    {
        var found = Token().Matches(output).Select(match => match.Value).ToList();
        if (found.Count == 0)
        {
            return true;
        }

        var known = inputs.SelectMany(input => Token().Matches(input).Select(match => match.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found.All(known.Contains);
    }

    [GeneratedRegex(@"\[[^\[\]\r\n]{1,40}\]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Token();
}
