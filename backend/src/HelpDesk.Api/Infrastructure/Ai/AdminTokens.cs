using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The tokens the Admin's assistant works with: <c>[REQ_3]</c> for a request and <c>[NAME_2]</c> for a person. A model may write one
/// without its brackets or in lower case, which is the same token, so it is put in the one form the checks know. Anything that does not
/// look like a token is left alone and then fails the checks.
/// </summary>
public static partial class AdminTokens
{
    public static string Normalise(string value)
    {
        var trimmed = value.Trim().Trim('[', ']').Trim();
        return Bare().IsMatch(trimmed) ? $"[{trimmed.ToUpperInvariant()}]" : value;
    }

    public static bool IsRequest(string value) => RequestToken().IsMatch(value);

    /// <summary>The first request token written in a text, such as the one a typed reference was turned into.</summary>
    public static string? FirstRequestIn(string text)
    {
        var match = RequestInText().Match(text);
        return match.Success ? match.Value : null;
    }

    public static bool IsPerson(string value) => PersonToken().IsMatch(value);

    [GeneratedRegex(@"^(?:REQ|NAME)_\d{1,4}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Bare();

    [GeneratedRegex(@"^\[REQ_\d{1,3}\]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RequestToken();

    [GeneratedRegex(@"\[REQ_\d{1,3}\]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RequestInText();

    [GeneratedRegex(@"^\[NAME_\d{1,4}\]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PersonToken();
}
