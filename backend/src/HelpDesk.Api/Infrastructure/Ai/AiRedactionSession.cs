using System.Globalization;
using System.Text.RegularExpressions;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// Takes identifiers out of text before a model sees it, and puts them back into what the model writes. Web addresses, email
/// addresses, people's names from the directory, IP addresses, asset tags, phone numbers and long numbers become placeholders
/// such as <c>[EMAIL_1]</c>. The same value always gets the same placeholder inside one session, so a conversation sent turn
/// by turn keeps its meaning, and <see cref="Restore"/> gives the Requester back their own words in the draft.
/// A session belongs to one call. Detection is by pattern: a name that is not in the directory is not recognised.
/// </summary>
public sealed partial class AiRedactionSession
{
    private const int MinimumNameLength = 5;
    private const int MinimumPhoneDigits = 9;
    private const int MaximumPhoneDigits = 15;

    private readonly Dictionary<string, string> placeholderByOriginal = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> originalByPlaceholder = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> counters = new(StringComparer.Ordinal);
    private readonly Regex? names;

    public AiRedactionSession(IEnumerable<string>? knownNames = null)
    {
        var usable = (knownNames ?? [])
            .Select(name => AiText.Clean(name, 100))
            .Where(name => name.Length >= MinimumNameLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(name => name.Length)
            .Select(Regex.Escape)
            .ToArray();

        if (usable.Length > 0)
        {
            // A name is matched as a whole phrase, in any letter case, and never inside a longer word.
            names = new Regex(
                $@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', usable)})(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// The placeholder for one value, made on demand and the same every time. It is for the people an assistant talks about, so even a name
    /// too short for the text matching to find still never reaches a model, and <see cref="Restore"/> gives the name back.
    /// </summary>
    public string PlaceholderFor(string kind, string original) => Placeholder(kind, original);

    /// <summary>How many different values have been replaced so far.</summary>
    public int Count => originalByPlaceholder.Count;

    /// <summary>
    /// Cleans the text (hidden characters could split an address and dodge the patterns) and replaces what is private.
    /// </summary>
    public string Redact(string? text, int maxLength = AiText.MaxInputLength)
    {
        var value = AiText.Clean(text, maxLength);
        if (value.Length == 0)
        {
            return value;
        }

        value = UrlPattern().Replace(value, match => Placeholder("URL", match.Value));
        value = EmailPattern().Replace(value, match => Placeholder("EMAIL", match.Value));
        if (names is not null)
        {
            value = names.Replace(value, match => Placeholder("NAME", match.Value));
        }

        value = Ipv4Pattern().Replace(value, match => IsIpv4(match.Value) ? Placeholder("IP", match.Value) : match.Value);
        value = Ipv6Pattern().Replace(value, match => Placeholder("IP", match.Value));
        value = AssetTagPattern().Replace(value, match => Placeholder("ASSET", match.Value));
        value = PhonePattern().Replace(value, match => IsPhone(match.Value) ? Placeholder("PHONE", match.Value) : match.Value);
        value = LongNumberPattern().Replace(value, match => Placeholder("NUMBER", match.Value));
        return value;
    }

    /// <summary>
    /// Puts the original values back in place of their placeholders. A placeholder this session never made (a model can invent
    /// one) is removed, so it can never reach a form as text.
    /// </summary>
    public string Restore(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return PlaceholderPattern().Replace(text, match =>
            originalByPlaceholder.TryGetValue(match.Value, out var original) ? original : string.Empty);
    }

    private string Placeholder(string kind, string original)
    {
        var key = $"{kind}:{original}";
        if (placeholderByOriginal.TryGetValue(key, out var existing))
        {
            return existing;
        }

        counters.TryGetValue(kind, out var count);
        counters[kind] = ++count;
        var placeholder = $"[{kind}_{count.ToString(CultureInfo.InvariantCulture)}]";
        placeholderByOriginal[key] = placeholder;
        originalByPlaceholder[placeholder] = original;
        return placeholder;
    }

    private static bool IsIpv4(string value) =>
        value.Split('.').All(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var octet) && octet <= 255);

    /// <summary>A phone number has 9 to 15 digits. Dates and times, which have fewer, are left alone.</summary>
    private static bool IsPhone(string value)
    {
        var digits = value.Count(char.IsAsciiDigit);
        return digits is >= MinimumPhoneDigits and <= MaximumPhoneDigits && !IsoDatePattern().IsMatch(value);
    }

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.]*\d)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Ipv4Pattern();

    // Five or more groups, or a "::" shortcut, so a time such as 10:30:45 is not taken for an address.
    [GeneratedRegex(@"(?<![\w:])(?:(?:[0-9a-fA-F]{1,4}:){4,7}[0-9a-fA-F]{1,4}|(?:[0-9a-fA-F]{1,4}:){1,6}:(?:[0-9a-fA-F]{1,4}(?::[0-9a-fA-F]{1,4}){0,5})?)(?![\w:])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Ipv6Pattern();

    // LT-4521, DSK-0099, LT4521, PC12345: two to five letters, an optional hyphen, then the number.
    [GeneratedRegex(@"\b(?:[A-Za-z]{2,5}-\d{3,10}(?:-\d{2,10})?|[A-Za-z]{2,4}\d{4,8})\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AssetTagPattern();

    [GeneratedRegex(@"(?<![\w\[])[+(]?\d[\d\s().\-]{7,}\d(?![\w\]])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"\b\d{6,}\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LongNumberPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IsoDatePattern();

    [GeneratedRegex(@"\[(?:URL|EMAIL|NAME|IP|ASSET|PHONE|NUMBER)_\d+\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PlaceholderPattern();
}
