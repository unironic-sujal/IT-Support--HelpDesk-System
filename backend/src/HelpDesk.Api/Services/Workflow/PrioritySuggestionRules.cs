using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;

namespace HelpDesk.Api.Services.Workflow;

/// <summary>What the rules recommend: the priority to move to and the facts behind it, as plain sentences.</summary>
public sealed record PriorityAdvice(Priority Target, IReadOnlyList<string> Reasons);

/// <summary>
/// Turns what a request says about its urgency into a recommended priority (US-11.5). The model only answers four yes or no
/// questions; these rules do the rest, so the result can be explained and tested. The start is the priority the sub-category
/// gives a new request. Each sign of urgency moves it up one step (at most two steps in all), and a workaround or "not urgent" moves
/// it down one. The answer is never below what the sub-category allows, and it never argues against a person's own choice: someone
/// who already raised a request further than the rules would is left alone.
/// </summary>
public static class PrioritySuggestionRules
{
    /// <summary>This many other open requests for the same sub-category in <see cref="ClusterWindowHours"/> hours look like one problem for many people.</summary>
    public const int ClusterThreshold = 3;

    public const int ClusterWindowHours = 24;

    public const int MostSteps = 2;

    /// <summary>
    /// The advice for a request, or null when there is nothing to say: no sign of urgency either way, or the request already has a
    /// priority at or beyond the recommended one in the same direction.
    /// </summary>
    /// <param name="current">The priority the request has now.</param>
    /// <param name="baseline">The priority the sub-category gives a new request.</param>
    /// <param name="lowestAllowed">The least urgent priority the sub-category allows.</param>
    /// <param name="cues">What the text says about urgency.</param>
    /// <param name="otherOpenRecently">Other open requests for the same sub-category raised within the window.</param>
    public static PriorityAdvice? Advise(Priority current, Priority baseline, Priority lowestAllowed, UrgencyCues cues, int otherOpenRecently)
    {
        var reasons = new List<string>();
        var raise = 0;

        if (cues.BlocksWork)
        {
            raise++;
            reasons.Add("The request says the work is blocked.");
        }

        if (cues.AffectsMany)
        {
            raise++;
            reasons.Add("The request says more than one person is affected.");
        }

        if (cues.HasDeadline)
        {
            raise++;
            reasons.Add("The request mentions a deadline or an event that depends on it.");
        }

        if (otherOpenRecently >= ClusterThreshold)
        {
            raise++;
            reasons.Add($"{otherOpenRecently} other open requests for this sub-category were raised in the last {ClusterWindowHours} hours.");
        }

        var steps = Math.Min(raise, MostSteps);
        if (cues.HasWorkaround)
        {
            steps--;
            reasons.Add("The request says there is a workaround, or that it is not urgent.");
        }

        if (steps == 0)
        {
            return null;
        }

        var target = (Priority)Math.Clamp((int)baseline - steps, (int)Priority.Critical, (int)lowestAllowed);

        // A smaller number is more urgent. Raising is only suggested when the request is less urgent than the target, lowering only
        // when it is more urgent than the target.
        var worthSaying = steps > 0 ? target < current : target > current;
        return worthSaying ? new PriorityAdvice(target, reasons) : null;
    }
}
