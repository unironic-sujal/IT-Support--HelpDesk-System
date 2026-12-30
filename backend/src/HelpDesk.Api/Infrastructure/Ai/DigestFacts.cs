using System.Globalization;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>One of the busiest sub-categories of the period, with how many requests it had in the period before.</summary>
public sealed record DigestSubCategoryFact(string Name, int Created, int PreviousCreated);

/// <summary>The day of the period on which most requests were raised, and how many.</summary>
public sealed record DigestBusiestDay(DateOnly Day, int Created);

/// <summary>One line of the numbers: what it is and its value, written the way the model is given it and the Admin is shown it.</summary>
public sealed record DigestFact(string Label, string Value);

/// <summary>
/// The numbers of the digest, worked out by the help desk from grouped queries. They are the only figures a model may use: the digest
/// is a reading of these, never a calculation. Nothing here names a person.
/// </summary>
public sealed record DigestFacts(
    int Days,
    int Created,
    int PreviousCreated,
    int Resolved,
    int OpenNow,
    int Overdue,
    int AtRisk,
    int OpenOutages,
    int? AverageResolveMinutes,
    int? PreviousAverageResolveMinutes,
    IReadOnlyList<DigestSubCategoryFact> TopSubCategories,
    double? AverageRating,
    int RatingCount,
    int LowRatings,
    int PreviousResolved = 0,
    int? SlaMetPercent = null,
    int? PreviousSlaMetPercent = null,
    int Reopened = 0,
    int OutagesRaised = 0,
    DigestBusiestDay? BusiestDay = null,
    double? PreviousAverageRating = null,
    int Unassigned = 0,
    int OnHold = 0,
    int WaitingForApproval = 0,
    int ApprovalsWaitingTooLong = 0,
    int OutagesOverdue = 0,
    int CriticalOrHigh = 0,
    int VpnEndingSoon = 0,
    int VpnWindowDays = 0,
    int RequesterReplied = 0,
    int ReassignAsked = 0)
{
    /// <summary>The ratings are on a scale of 1 to 5. A score of 2 or lower is a low one.</summary>
    public const int LowScore = 2;

    /// <summary>False when nothing was raised, resolved or rated in the period, so there is nothing for a model to read.</summary>
    public bool HasActivity => Created > 0 || Resolved > 0 || RatingCount > 0;

    /// <summary>
    /// The lines the model is given and the Admin can open under "Show the numbers". Labels hold no digits, so every number on the
    /// screen and in the prompt is in a value.
    /// </summary>
    public IReadOnlyList<DigestFact> Rows()
    {
        var rows = new List<DigestFact>
        {
            new("Period", $"the last {Number(Days)} days"),
            new("Raised in the period", $"{Number(Created)}, against {Number(PreviousCreated)} in the period before"),
            new("Resolved in the period", $"{Number(Resolved)}, against {Number(PreviousResolved)} in the period before"),
            new("Resolved within their deadline", SlaMet()),
            new("Average time to resolve", ResolveTime()),
            new("Reopened in the period", Number(Reopened)),
        };

        if (BusiestDay is { Created: > 0 } busiest)
        {
            rows.Add(new DigestFact("Busiest day", $"{Number(busiest.Created)} raised on {busiest.Day.ToString("d MMMM", CultureInfo.InvariantCulture)}"));
        }

        rows.AddRange(
        [
            new DigestFact("Outages raised in the period", Number(OutagesRaised)),
            new DigestFact("Open now", Number(OpenNow)),
            new DigestFact("Open and past their deadline now", Number(Overdue)),
            new DigestFact("Open and close to their deadline now", Number(AtRisk)),
            new DigestFact("Open outages now", OpenOutages == 0 ? Number(OpenOutages) : $"{Number(OpenOutages)}, of which {Number(OutagesOverdue)} past their deadline"),
            new DigestFact("Open with Critical or High priority now", Number(CriticalOrHigh)),
            new DigestFact("Open and not assigned to anyone now", Number(Unassigned)),
            new DigestFact("On hold now", Number(OnHold)),
            new DigestFact("On hold although the requester has answered now", Number(RequesterReplied)),
            new DigestFact("Waiting for an approval now", Number(WaitingForApproval)),
            new DigestFact("Approvals waiting longer than the reminder time", Number(ApprovalsWaitingTooLong)),
            new DigestFact("Asked to be handed to someone else now", Number(ReassignAsked)),
        ]);

        if (VpnWindowDays > 0)
        {
            rows.Add(new DigestFact("VPN access ending soon", $"{Number(VpnEndingSoon)} within the next {Number(VpnWindowDays)} days"));
        }

        rows.AddRange(TopSubCategories.Select(item => new DigestFact(item.Name, $"{Number(item.Created)} raised, against {Number(item.PreviousCreated)} in the period before")));

        rows.Add(new DigestFact(
            "Average rating",
            AverageRating is { } rating ? $"{Rating(rating)} out of 5, from {Number(RatingCount)} {(RatingCount == 1 ? "rating" : "ratings")}{PreviousRating()}" : "no ratings in the period"));
        if (RatingCount > 0)
        {
            rows.Add(new DigestFact("Low ratings", $"{Number(LowRatings)} (a score of {Number(LowScore)} or lower)"));
        }

        return rows;
    }

    /// <summary>The numbers a model may write: those in the values of <see cref="Rows"/>.</summary>
    public IReadOnlySet<string> AllowedNumbers() =>
        Rows().SelectMany(row => AiNumbers.In(row.Value)).ToHashSet(StringComparer.Ordinal);

    /// <summary>"45 minutes", "5.5 hours" or "3.5 days", for the average time from raising to resolving.</summary>
    public static string Duration(int minutes)
    {
        if (minutes < 90)
        {
            return minutes == 1 ? "1 minute" : $"{Number(minutes)} minutes";
        }

        if (minutes < 48 * 60)
        {
            var hours = (minutes / 60.0).ToString("0.#", CultureInfo.InvariantCulture);
            return hours == "1" ? "1 hour" : $"{hours} hours";
        }

        var days = (minutes / 1440.0).ToString("0.#", CultureInfo.InvariantCulture);
        return $"{days} days";
    }

    public static string Rating(double rating) => rating.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private string SlaMet() => SlaMetPercent is { } met
        ? PreviousSlaMetPercent is { } before ? $"{Number(met)}%, against {Number(before)}% in the period before" : $"{Number(met)}%"
        : "nothing was resolved in the period";

    private string PreviousRating() => PreviousAverageRating is { } before ? $", against {Rating(before)} in the period before" : string.Empty;

    private string ResolveTime()
    {
        if (AverageResolveMinutes is not { } current)
        {
            return "nothing was resolved in the period";
        }

        return PreviousAverageResolveMinutes is { } previous
            ? $"{Duration(current)}, against {Duration(previous)} in the period before"
            : Duration(current);
    }
}

/// <summary>
/// What a provider is asked to read for the Admin's digest: the numbers, the redacted comments Requesters left with their ratings
/// (empty unless there are enough to see a pattern) and the names in the directory. The names are never sent to a model: they are only
/// used to check that the answer does not mention a person.
/// </summary>
public sealed record DigestRequest(DigestFacts Facts, IReadOnlyList<string> Comments, IReadOnlyList<string> People);

/// <summary>
/// The digest as a provider writes it. A headline, up to three highlights, up to two things to watch and up to three themes in the
/// Requesters' own comments. It is advice for the Admin to read, never acted on.
/// </summary>
public sealed record DigestAnswer(string Headline, IReadOnlyList<string> Highlights, IReadOnlyList<string> Watch, IReadOnlyList<string> Themes);
