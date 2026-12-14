using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The rule that keeps a model from inventing figures: every number in what it wrote must be one the help desk gave it. A number
/// is a run of digits with an optional decimal part. Words for numbers are not numbers here.
/// </summary>
public static partial class AiNumbers
{
    /// <summary>The numbers in a text, as written.</summary>
    public static IEnumerable<string> In(string text) => Pattern().Matches(text).Select(match => match.Value);

    /// <summary>True when every number in the text is one of the allowed ones.</summary>
    public static bool UsesOnly(string text, IReadOnlySet<string> allowed) => In(text).All(allowed.Contains);

    [GeneratedRegex(@"\d+(?:\.\d+)?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();
}
