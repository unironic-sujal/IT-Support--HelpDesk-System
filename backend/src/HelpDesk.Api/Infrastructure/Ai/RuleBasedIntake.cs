using System.Globalization;
using System.Text.RegularExpressions;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The interviewer that needs no model. It reads the whole conversation again on every turn (nothing is stored between turns),
/// picks the sub-category whose name best matches what the person wrote, fills the details it can find, and asks for the next
/// missing one in a fixed order. It works without a key, and it is what runs when a model fails, so the chat never stops.
/// It sees the redacted text, so an asset tag arrives as a placeholder such as <c>[ASSET_1]</c>, which the caller restores.
/// </summary>
internal static partial class RuleBasedIntake
{
    private const double MinimumNameScore = 3;
    private const double CueWeight = 3;
    private const int MaximumTitleLength = 150;
    private const int MaximumDescriptionLength = 2000;
    private const int MinimumDescriptionLength = 10;
    private const int MaximumReasonLength = 500;
    private const int MinimumReasonLength = 10;

    private static readonly HashSet<string> Stopwords =
    [
        "the", "and", "for", "with", "from", "not", "can", "this", "that", "have", "has", "are", "was", "but", "you", "your",
        "our", "all", "any", "one", "get", "got", "out", "off", "its", "too", "very", "just", "need", "want", "please", "help",
    ];

    /// <summary>Words people use, and the words of a sub-category name they point to (all lower case, singular).</summary>
    private static readonly (string[] Words, string[] Targets)[] Synonyms =
    [
        (["laptop", "computer", "pc", "desktop", "notebook", "monitor", "screen", "keyboard", "mouse", "battery", "charger", "boot", "docking", "headset"], ["hardware"]),
        (["install", "installation", "software", "app", "application", "program", "licence", "license", "upgrade"], ["software", "installation"]),
        (["wifi", "internet", "network", "connection", "ethernet", "lan", "router", "wireless"], ["network"]),
        (["outage", "server", "everyone", "nobody", "whole", "unreachable"], ["server", "outage"]),
        (["permission", "account", "folder", "shared", "share"], ["account", "access"]),
        (["password", "passwd", "locked", "lockout", "forgot", "forgotten", "unlock", "reset"], ["password", "reset", "account", "unlock"]),
        (["vpn", "remote"], ["vpn"]),
        (["email", "mail", "outlook", "mailbox", "calendar", "teams", "distribution"], ["email", "collaboration"]),
        (["printer", "print", "scanner", "toner", "peripheral"], ["printer", "peripheral"]),
    ];

    private static readonly (string Name, string[] Words)[] Devices =
    [
        (nameof(DeviceType.Laptop), ["laptop", "notebook", "macbook"]),
        (nameof(DeviceType.Desktop), ["desktop", "pc", "tower", "workstation"]),
        (nameof(DeviceType.Monitor), ["monitor", "screen", "display"]),
        (nameof(DeviceType.Printer), ["printer", "scanner"]),
        (nameof(DeviceType.Mobile), ["phone", "mobile", "tablet", "ipad", "iphone", "android"]),
    ];

    /// <summary>Words that do not say which system: a name made only of these is asked for again.</summary>
    private static readonly HashSet<string> GenericSystemWords =
    [
        "a", "an", "the", "my", "our", "your", "this", "that", "it", "them", "some", "new", "another", "other", "one", "all", "everything", "something",
        "system", "systems", "application", "applications", "app", "software", "tool", "portal", "server", "folder", "folders", "drive", "shared", "share",
        "file", "files", "account", "site", "website", "database", "network", "internet", "company", "office", "work", "team",
    ];

    private static readonly string[] WeekdayNames = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    private static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    public static IntakeTurn Run(IntakeRequest request)
    {
        var assistantTexts = request.Messages.Where(message => !message.FromUser).Select(message => message.Text).ToList();
        var problems = new List<string>();
        var answers = new Dictionary<string, string>();

        // A reply to one of the assistant's own questions is an answer. Anything else is the person describing the problem.
        string? asked = null;
        foreach (var message in request.Messages)
        {
            if (!message.FromUser)
            {
                asked = IntakeQuestions.Detect(message.Text);
                continue;
            }

            if (asked is not null and not (IntakeFields.SubCategory or IntakeFields.Description))
            {
                answers[asked] = message.Text;
            }
            else
            {
                problems.Add(message.Text);
            }

            asked = null;
        }

        var problemText = string.Join(' ', problems);
        var subCategory = Classify(problemText, request.SubCategories);
        var allUserText = string.Join(' ', request.Messages.Where(message => message.FromUser).Select(message => message.Text));

        var title = problems.Count == 0 ? null : IntakeText.FirstSentence(problems[0], MaximumTitleLength);
        var description = problems.Count == 0 ? null : Cut(problemText, MaximumDescriptionLength);

        string? assetTag = null;
        string? deviceType = null;
        string? targetSystem = null;
        DateOnly? startDate = null;
        int? months = null;
        string? reason = null;

        if (subCategory is not null)
        {
            if (subCategory.AssetTag != FieldRule.Hidden)
            {
                var placeholder = AssetPlaceholder().Match(allUserText);
                assetTag = AssetTagFrom(answers.GetValueOrDefault(IntakeFields.AssetTag)) ?? (placeholder.Success ? placeholder.Value : null);
            }

            if (subCategory.DeviceType != FieldRule.Hidden)
            {
                deviceType = DeviceFrom(answers.GetValueOrDefault(IntakeFields.DeviceType), allowOther: true) ?? DeviceFrom(problemText, allowOther: false);
            }

            if (subCategory.NeedsTargetSystem)
            {
                var cleaned = Cut(AiText.Clean(answers.GetValueOrDefault(IntakeFields.TargetSystem), 100), 100);
                targetSystem = cleaned.Length == 0 ? SystemIn(problemText) : cleaned;
            }

            if (subCategory.NeedsVpnDetails)
            {
                startDate = ParseDate(answers.GetValueOrDefault(IntakeFields.VpnStartDate), request.Today, allowRelative: true)
                    ?? ParseDate(problemText, request.Today, allowRelative: true);
                months = ParseMonths(answers.GetValueOrDefault(IntakeFields.VpnDurationMonths), bare: true)
                    ?? ParseMonths(problemText, bare: false);
                var reasonAnswer = Cut(AiText.Clean(answers.GetValueOrDefault(IntakeFields.VpnReason), MaximumReasonLength), MaximumReasonLength);
                reason = reasonAnswer.Length >= MinimumReasonLength ? reasonAnswer : ReasonIn(problemText);
            }
        }

        var next = NextQuestion(subCategory, description, assetTag, deviceType, targetSystem, startDate, months, reason, assistantTexts);
        var reply = next switch
        {
            null when HasGaps(subCategory, description, assetTag, deviceType, targetSystem, startDate, months, reason) =>
                "I could not get everything in the chat. You can continue in the form to finish the rest.",
            null => "Thank you, I have what I need.",
            _ => IntakeQuestions.Ask(next, request.Today, problems.Count > 0),
        };

        return new IntakeTurn(
            reply,
            subCategory?.Id,
            title,
            description,
            assetTag,
            deviceType,
            targetSystem,
            startDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            months,
            reason);
    }

    private static string? NextQuestion(
        IntakeSubCategory? subCategory,
        string? description,
        string? assetTag,
        string? deviceType,
        string? targetSystem,
        DateOnly? startDate,
        int? months,
        string? reason,
        List<string> assistantTexts)
    {
        var gaps = Gaps(subCategory, description, assetTag, deviceType, targetSystem, startDate, months, reason);
        return gaps.FirstOrDefault(field => IntakeQuestions.TimesAsked(assistantTexts, field) < IntakeQuestions.MaximumAsks);
    }

    private static bool HasGaps(IntakeSubCategory? subCategory, string? description, string? assetTag, string? deviceType, string? targetSystem, DateOnly? startDate, int? months, string? reason) =>
        Gaps(subCategory, description, assetTag, deviceType, targetSystem, startDate, months, reason).Count > 0;

    /// <summary>What is still missing, in the order the questions are asked.</summary>
    private static List<string> Gaps(IntakeSubCategory? subCategory, string? description, string? assetTag, string? deviceType, string? targetSystem, DateOnly? startDate, int? months, string? reason)
    {
        var gaps = new List<string>();
        if (subCategory is null)
        {
            gaps.Add(IntakeFields.SubCategory);
            return gaps;
        }

        if (description is null || description.Length < MinimumDescriptionLength)
        {
            gaps.Add(IntakeFields.Description);
        }

        if (subCategory.AssetTag == FieldRule.Required && assetTag is null)
        {
            gaps.Add(IntakeFields.AssetTag);
        }

        if (subCategory.DeviceType == FieldRule.Required && deviceType is null)
        {
            gaps.Add(IntakeFields.DeviceType);
        }

        if (subCategory.NeedsTargetSystem && targetSystem is null)
        {
            gaps.Add(IntakeFields.TargetSystem);
        }

        if (subCategory.NeedsVpnDetails)
        {
            if (startDate is null)
            {
                gaps.Add(IntakeFields.VpnStartDate);
            }

            if (months is null)
            {
                gaps.Add(IntakeFields.VpnDurationMonths);
            }

            if (reason is null)
            {
                gaps.Add(IntakeFields.VpnReason);
            }
        }

        return gaps;
    }

    /// <summary>
    /// The sub-category the words point to. Every distinct word the person wrote is a cue. A word that is part of a name counts
    /// fully for it; a common phrasing ("laptop", "boot") counts for a name in proportion to how closely the words it stands for
    /// match that name, so one stray word ("mail me") cannot outweigh several that point elsewhere. The description only
    /// breaks a tie, and a score under the minimum is no match.
    /// </summary>
    private static IntakeSubCategory? Classify(string text, IReadOnlyList<IntakeSubCategory> subCategories)
    {
        var cues = Tokens(text).ToHashSet();

        // "I cannot connect to the VPN" is about a connection that fails, not about getting access.
        if (cues.Contains("vpn") && ConnectionFault().IsMatch(text) && !WantsAccess().IsMatch(text))
        {
            cues.Remove("vpn");
            cues.Remove("access");
            cues.Remove("remote");
            cues.Add("network");
            cues.Add("connection");
        }

        IntakeSubCategory? best = null;
        var bestScore = 0.0;
        foreach (var subCategory in subCategories)
        {
            var name = Tokens(subCategory.Name).ToHashSet();
            var description = Tokens(subCategory.Description).ToHashSet();
            var score = cues.Sum(cue => CueScore(cue, name));
            if (score < MinimumNameScore)
            {
                continue;
            }

            score += Math.Min(cues.Count(cue => description.Contains(cue) && !name.Contains(cue)), 2);
            if (score > bestScore)
            {
                best = subCategory;
                bestScore = score;
            }
        }

        return best;
    }

    private static double CueScore(string cue, HashSet<string> name)
    {
        var score = name.Contains(cue) ? CueWeight : 0;
        foreach (var (words, targets) in Synonyms)
        {
            if (!words.Contains(cue))
            {
                continue;
            }

            var shared = targets.Count(name.Contains);
            if (shared > 0)
            {
                score = Math.Max(score, CueWeight * 2 * shared / (targets.Length + name.Count));
            }
        }

        return score;
    }

    private static IEnumerable<string> Tokens(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        var withoutPlaceholders = Placeholder().Replace(text, " ");
        foreach (Match match in Word().Matches(withoutPlaceholders.ToLowerInvariant()))
        {
            var token = match.Value;
            if (token.Length > 3 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal))
            {
                token = token[..^1];
            }

            if (token.Length >= 3 && !Stopwords.Contains(token))
            {
                yield return token;
            }
        }
    }

    private static string? AssetTagFrom(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return null;
        }

        var placeholder = AssetPlaceholder().Match(answer);
        if (placeholder.Success)
        {
            return placeholder.Value;
        }

        // A tag typed without a pattern the redaction knows. It must have a digit, so "dunno" is not taken for a tag.
        var single = answer.Trim().Trim('.', ',', ';', '!');
        return AssetTagShape().IsMatch(single) && single.Any(char.IsAsciiDigit) ? single : null;
    }

    /// <summary>
    /// The device a person named, when they named exactly one kind ("my laptop"). The words "screen" and "display" only count when
    /// nothing else is named, because "the screen of my laptop" is about the laptop. Two kinds of device ("my laptop and my
    /// printer") are ambiguous, so nothing is returned and the person is asked.
    /// </summary>
    internal static DeviceType? SingleDeviceIn(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var words = Word().Matches(text.ToLowerInvariant()).Select(match => match.Value).ToHashSet();
        var weak = new HashSet<string> { "screen", "display" };
        var strong = Devices
            .Where(device => device.Words.Any(word => words.Contains(word) && !weak.Contains(word)))
            .Select(device => device.Name)
            .ToList();
        var found = strong.Count > 0
            ? strong
            : Devices.Where(device => device.Words.Any(words.Contains)).Select(device => device.Name).ToList();
        return found.Count == 1 && Enum.TryParse<DeviceType>(found[0], out var type) ? type : null;
    }

    private static string? DeviceFrom(string? text, bool allowOther)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var words = Word().Matches(text.ToLowerInvariant()).Select(match => match.Value).ToHashSet();
        foreach (var (name, deviceWords) in Devices)
        {
            if (deviceWords.Any(words.Contains))
            {
                return name;
            }
        }

        return allowOther && words.Contains("other") ? nameof(DeviceType.Other) : null;
    }

    /// <summary>
    /// The system a person named while asking for access ("access to the finance shared folder"). Null when they only said "the system" or
    /// "a shared folder", because that does not say which one, and then it is asked.
    /// </summary>
    private static string? SystemIn(string text)
    {
        var match = NamedSystem().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var name = Cut(match.Groups[1].Value.Trim(), 100);
        var words = AnyWord().Matches(name.ToLowerInvariant()).Select(word => word.Value).ToList();
        return name.Length < 2 || words.Count == 0 || words.All(GenericSystemWords.Contains) ? null : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>The reason a person gave while asking, after "because" or "so that". Null when there is none long enough.</summary>
    private static string? ReasonIn(string text)
    {
        var match = StatedReason().Match(text);
        var reason = match.Success ? Cut(match.Groups[1].Value.Trim(), MaximumReasonLength) : string.Empty;
        return reason.Length < MinimumReasonLength ? null : char.ToUpperInvariant(reason[0]) + reason[1..];
    }

    private static int? ParseMonths(string? text, bool bare)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = (bare ? BareMonths() : NamedMonths()).Match(text.ToLowerInvariant());
        if (!match.Success)
        {
            return null;
        }

        return match.Groups[1].Value switch
        {
            "1" or "one" => 1,
            "2" or "two" => 2,
            "3" or "three" => 3,
            _ => null,
        };
    }

    private static DateOnly? ParseDate(string? text, DateOnly today, bool allowRelative)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var iso = IsoDate().Match(text);
        if (iso.Success && DateOnly.TryParseExact(iso.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        var lower = text.ToLowerInvariant();
        if (allowRelative)
        {
            if (Word().Matches(lower).Any(match => match.Value == "tomorrow"))
            {
                return today.AddDays(1);
            }

            if (Word().Matches(lower).Any(match => match.Value == "today"))
            {
                return today;
            }
        }

        var dayFirst = DayThenMonth().Match(lower);
        var monthFirst = MonthThenDay().Match(lower);
        var useDayFirst = dayFirst.Success && (!monthFirst.Success || dayFirst.Index <= monthFirst.Index);
        var chosen = useDayFirst ? dayFirst : monthFirst;
        if (!chosen.Success)
        {
            // "next Monday", when there is no date beside it: the first one after today.
            var named = Weekday().Match(lower);
            return allowRelative && named.Success
                ? today.AddDays(((Array.IndexOf(WeekdayNames, named.Groups[1].Value) - (int)today.DayOfWeek + 6) % 7) + 1)
                : null;
        }

        var day = int.Parse(chosen.Groups[useDayFirst ? 1 : 2].Value, CultureInfo.InvariantCulture);
        var month = Array.IndexOf(MonthNames, chosen.Groups[useDayFirst ? 2 : 1].Value) + 1;
        var yearGroup = chosen.Groups[3];
        var hasYear = yearGroup.Success;
        var year = hasYear ? int.Parse(yearGroup.Value, CultureInfo.InvariantCulture) : today.Year;
        if (year is < 2000 or > 2100 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return null;
        }

        var date = new DateOnly(year, month, day);
        if (!hasYear && date < today && day <= DateTime.DaysInMonth(year + 1, month))
        {
            date = new DateOnly(year + 1, month, day);
        }

        return date;
    }

    private static string Cut(string value, int maximum) => value.Length > maximum ? value[..maximum].TrimEnd() : value;

    [GeneratedRegex("[a-z]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Word();

    [GeneratedRegex(@"[\p{L}\p{N}_]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AnyWord();

    [GeneratedRegex(@"\b(?:can\s?not|can'?t|cannot|unable to|not|won'?t|doesn'?t|fails? to|keeps?|stopped|stops)\b.{0,30}\b(?:connect\w*|disconnect\w*|dropp?\w*|work\w*|respond\w*)|\b(?:disconnects|disconnecting|dropping|drops|is down|is slow|times? out|broken)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex ConnectionFault();

    [GeneratedRegex(@"\b(?:need|want|get|give|request|apply|extend|renew)\b[^.!?]{0,40}\b(?:vpn|access)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex WantsAccess();

    [GeneratedRegex(@"\b(?:access|permissions?|rights|account)\s+(?:to|for)\s+(?:use\s+|open\s+)?(?:the\s+|our\s+|my\s+)?(.{2,100}?)(?=\s+(?:so|because|for|to|as|since|please|by|from|until|and|but|asap)\b|[.,;:!?\n]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NamedSystem();

    [GeneratedRegex(@"\b(?:because|so that|so i can)\s+([^.!?\n]{4,500})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StatedReason();

    [GeneratedRegex(@"(?<!\b(?:last|since|every)\s)\b(sunday|monday|tuesday|wednesday|thursday|friday|saturday)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Weekday();

    [GeneratedRegex(@"\[[A-Za-z]+_\d+\]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\[ASSET_\d+\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AssetPlaceholder();

    [GeneratedRegex("^[A-Za-z0-9-]{3,20}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AssetTagShape();

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"\b(\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?(?:,?\s+(\d{4}))?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DayThenMonth();

    [GeneratedRegex(@"\b(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+(\d{1,2})(?:st|nd|rd|th)?\b(?:,?\s+(\d{4}))?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MonthThenDay();

    [GeneratedRegex(@"\b(1|2|3|one|two|three)\b(?:\s|-)*(?:months?|mo)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NamedMonths();

    [GeneratedRegex(@"\b(1|2|3|one|two|three)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BareMonths();
}
