using System.Globalization;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The digest without a model: sentences made from the numbers alone. It is used when no model is set up, when a model fails or
/// answers badly, and when nothing happened in the period. It has no themes, because those can only come from what people wrote.
/// </summary>
public static class DigestTemplates
{
    public static DigestAnswer Build(DigestFacts facts)
    {
        var days = DigestFacts.Number(facts.Days);
        var headline = facts.HasActivity
            ? $"{Count(facts.Created, "request")} raised and {DigestFacts.Number(facts.Resolved)} resolved in the last {days} days."
            : $"Nothing was raised, resolved or rated in the last {days} days.";

        var highlights = new List<string>();
        if (facts.AverageResolveMinutes is { } minutes)
        {
            highlights.Add(facts.PreviousAverageResolveMinutes is { } previous
                ? $"Requests took {DigestFacts.Duration(minutes)} on average to resolve, against {DigestFacts.Duration(previous)} in the period before."
                : $"Requests took {DigestFacts.Duration(minutes)} on average to resolve.");
        }

        if (facts.SlaMetPercent is { } met)
        {
            highlights.Add(facts.PreviousSlaMetPercent is { } metBefore
                ? $"{DigestFacts.Number(met)}% of the resolved requests were resolved within their deadline, against {DigestFacts.Number(metBefore)}% in the period before."
                : $"{DigestFacts.Number(met)}% of the resolved requests were resolved within their deadline.");
        }

        if (facts.TopSubCategories.FirstOrDefault() is { Created: > 0 } top)
        {
            highlights.Add($"{top.Name} was the busiest area, with {Count(top.Created, "request")} raised, against {DigestFacts.Number(top.PreviousCreated)} in the period before.");
        }

        if (facts.AverageRating is { } rating)
        {
            highlights.Add(facts.PreviousAverageRating is { } ratedBefore
                ? $"{Count(facts.RatingCount, "resolution")} rated, {DigestFacts.Rating(rating)} out of 5 on average, against {DigestFacts.Rating(ratedBefore)} in the period before."
                : $"{Count(facts.RatingCount, "resolution")} rated, {DigestFacts.Rating(rating)} out of 5 on average.");
        }

        if (facts.BusiestDay is { Created: > 0 } day)
        {
            highlights.Add($"The busiest day was {day.Day.ToString("d MMMM", CultureInfo.InvariantCulture)}, with {Count(day.Created, "request")} raised.");
        }

        var watch = new List<string>();
        if (facts.OpenOutages > 0)
        {
            watch.Add(facts.OutagesOverdue > 0
                ? $"{Count(facts.OpenOutages, "outage")} still open, {DigestFacts.Number(facts.OutagesOverdue)} past {(facts.OutagesOverdue == 1 ? "its" : "their")} deadline."
                : $"{Count(facts.OpenOutages, "outage")} still open.");
        }

        if (facts.Overdue > 0)
        {
            watch.Add($"{Count(facts.Overdue, "open request")} past {(facts.Overdue == 1 ? "its" : "their")} deadline.");
        }

        if (facts.ApprovalsWaitingTooLong > 0)
        {
            watch.Add($"{Count(facts.ApprovalsWaitingTooLong, "approval")} waiting longer than the reminder time.");
        }

        if (facts.AtRisk > 0)
        {
            watch.Add($"{Count(facts.AtRisk, "open request")} close to {(facts.AtRisk == 1 ? "its" : "their")} deadline.");
        }

        if (facts.Unassigned > 0)
        {
            watch.Add($"{Count(facts.Unassigned, "open request")} not assigned to anyone.");
        }

        if (facts.RequesterReplied > 0)
        {
            watch.Add($"{Count(facts.RequesterReplied, "request")} still on hold although the requester has answered.");
        }

        if (facts.ReassignAsked > 0)
        {
            watch.Add($"{Count(facts.ReassignAsked, "request")} waiting for a decision on handing {(facts.ReassignAsked == 1 ? "it" : "them")} to someone else.");
        }

        if (facts.LowRatings > 0)
        {
            watch.Add($"{Count(facts.LowRatings, "resolution")} rated {DigestFacts.Number(DigestFacts.LowScore)} or lower.");
        }

        if (facts.Reopened > 0)
        {
            watch.Add($"{Count(facts.Reopened, "request")} reopened in the period.");
        }

        return new DigestAnswer(headline, highlights.Take(DigestChecks.MaxHighlights).ToList(), watch.Take(DigestChecks.MaxWatch).ToList(), []);
    }

    private static string Count(int value, string noun) => $"{DigestFacts.Number(value)} {noun}{(value == 1 ? string.Empty : "s")}";
}
