using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// What an answer for the digest must satisfy before it is shown. The numbers are the help desk's, so a figure that is not among the
/// given ones is a made-up figure. The digest is about the team and the work, never about a person, so an answer that names someone,
/// or holds a placeholder for a private detail, is not used.
/// </summary>
public static partial class DigestChecks
{
    public const int MaxHeadline = 160;
    public const int MaxLine = 200;
    public const int MaxTheme = 60;
    public const int MaxHighlights = 4;
    public const int MaxWatch = 3;
    public const int MaxThemes = 3;

    /// <summary>The fewest comments that make a pattern. With fewer, the model is given none and may not report themes.</summary>
    public const int MinimumComments = 3;

    /// <summary>The most comments a model is given.</summary>
    public const int MaximumComments = 30;

    public static bool IsUsable(DigestAnswer answer, DigestRequest request, Func<string?, int, bool> isSafeText)
    {
        if (!isSafeText(answer.Headline, MaxHeadline)
            || answer.Highlights.Count > MaxHighlights
            || answer.Watch.Count > MaxWatch
            || answer.Themes.Count > MaxThemes
            || answer.Highlights.Any(line => !isSafeText(line, MaxLine))
            || answer.Watch.Any(line => !isSafeText(line, MaxLine))
            || answer.Themes.Any(theme => !isSafeText(theme, MaxTheme)))
        {
            return false;
        }

        // A theme is something people wrote. Without enough comments there is nothing to find a theme in.
        if (answer.Themes.Count > 0 && request.Comments.Count < MinimumComments)
        {
            return false;
        }

        var allowed = request.Facts.AllowedNumbers();
        var names = Names(request.People);
        return Texts(answer).All(text =>
            AiNumbers.UsesOnly(text, allowed)
            && AiPlaceholders.OnlyKnown(text, [])
            && (names is null || !names.IsMatch(text)));
    }

    /// <summary>The names to look for: each full name, and each first name of three letters or more. Written as whole words, in any letter case.</summary>
    private static Regex? Names(IEnumerable<string> people)
    {
        var parts = people
            .Select(name => AiText.Clean(name, 100))
            .Where(name => name.Length > 0)
            .SelectMany(name => new[] { name, name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0] })
            .Where(name => name.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(name => name.Length)
            .Select(Regex.Escape)
            .ToArray();

        return parts.Length == 0
            ? null
            : new Regex(
                $@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', parts)})(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
    }

    private static IEnumerable<string> Texts(DigestAnswer answer) =>
        new[] { answer.Headline }.Concat(answer.Highlights).Concat(answer.Watch).Concat(answer.Themes);
}
