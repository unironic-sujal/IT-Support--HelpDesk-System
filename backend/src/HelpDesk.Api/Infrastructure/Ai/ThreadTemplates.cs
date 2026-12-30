using System.Globalization;
using System.Text.RegularExpressions;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The wording used without a model, and when a model's answer cannot be used: a catch-up made of counts, the last message and whose
/// turn it is, and a reply that fits where the request stands and passes on what the member of staff wrote. Both are made only from the
/// thread given.
/// </summary>
public static partial class ThreadTemplates
{
    private const int LastMessageLength = 120;

    public const string GenericReply = "Thanks for your request. I am looking into it and will update you here as soon as I know more.";

    public static IReadOnlyList<string> CatchUp(ThreadRequest request)
    {
        var requester = request.Messages.Count(message => message.Voice == ThreadVoice.Requester);
        var support = request.Messages.Count(message => message.Voice == ThreadVoice.Support);
        var notes = request.Messages.Count(message => message.Voice == ThreadVoice.InternalNote);

        var counts = $"{Number(requester)} from the requester, {Number(support)} from support";
        if (notes > 0)
        {
            counts += $", {Number(notes)} internal {(notes == 1 ? "note" : "notes")}";
        }

        var total = request.Messages.Count;
        var lines = new List<string> { $"{Number(total)} {(total == 1 ? "message" : "messages")} so far: {counts}." };

        if (request.Messages.LastOrDefault() is { } last)
        {
            var text = last.Text.Replace('\n', ' ');
            lines.Add($"Last message ({Who(last)}, {last.When}): {(text.Length > LastMessageLength ? text[..LastMessageLength].TrimEnd() + "..." : text)}");
        }

        lines.Add(Standing(request));
        return lines;
    }

    public static string ReplyDraft(ReplyDraftRequest request)
    {
        var hint = Addressed(request.Hint);
        var moment = request.Thread.Facts?.Moment;
        var supportWrote = request.Thread.Messages.Any(message => message.Voice == ThreadVoice.Support);

        if (hint.Length > 0)
        {
            var thanks = moment switch
            {
                ThreadMoment.Answered => "Thanks for the information. ",
                ThreadMoment.RequesterWrote or ThreadMoment.WroteAfterResolved => "Thanks for your message. ",
                ThreadMoment.Reopened => "Thanks for letting us know that this is not fixed yet. ",
                null or ThreadMoment.NotStarted => "Thanks for your request. ",
                ThreadMoment.InProgress when !supportWrote => "Thanks for your request. ",
                _ => string.Empty,
            };
            return $"{thanks}{char.ToUpperInvariant(hint[0])}{hint[1..]}{(hint[^1] is '.' or '!' or '?' ? string.Empty : ".")}";
        }

        return moment switch
        {
            ThreadMoment.Answered => "Thanks for the information. I will go through it and update you here.",
            ThreadMoment.RequesterWrote => "Thanks for your message. I am looking into it and will update you here as soon as I know more.",
            ThreadMoment.Reopened => "Thanks for letting us know that this is not fixed yet. I am looking into it again and will update you here as soon as I know more.",
            ThreadMoment.AskedForInformation => "We still need some information from you before we can go on. Please answer the question in this conversation when you can.",
            ThreadMoment.WaitingForApproval => "Your request is waiting for an approval. You will see the decision here, on your request.",
            ThreadMoment.WaitingForThirdParty => "Your request is on hold while we wait for a third party. I will update you here as soon as I know more.",
            ThreadMoment.Resolved => "This request is resolved. If the problem comes back, you can reopen it from its page and tell us what you see.",
            ThreadMoment.WroteAfterResolved => "Thanks for your message. If this is not fixed, you can reopen the request from its page and tell us what you see.",
            ThreadMoment.ClosedByRejection => "This request was closed because its approval was rejected, so it cannot be reopened. If you still need this, please raise a new request.",
            ThreadMoment.InProgress when supportWrote => "I am still working on your request and will update you here as soon as I know more.",
            _ => GenericReply,
        };
    }

    /// <summary>The status, whose turn it is and what staff should not miss, in one line.</summary>
    private static string Standing(ThreadRequest request)
    {
        var line = $"Status: {request.Status}.";
        if (request.Facts is not { } facts)
        {
            return line;
        }

        line += $" Waiting on: {facts.WaitingOn}.";
        if (facts.Reopened > 0)
        {
            line += $" Reopened {(facts.Reopened == 1 ? "once" : $"{Number(facts.Reopened)} times")}.";
        }

        return facts.ReassignReason is null ? line : line + " The Assignee asks for someone else to take it.";
    }

    private static string Who(ThreadMessage message)
    {
        var fromApprover = message.About == AiWords.About(CommentKind.Approval, null) || message.About == AiWords.About(CommentKind.Rejection, null);
        var who = message.Voice switch
        {
            ThreadVoice.Requester => "the requester",
            ThreadVoice.Support => fromApprover ? "the approver" : "support",
            _ => "an internal note",
        };
        return message.About is null ? who : $"{who}, {message.About}";
    }

    /// <summary>
    /// A note is written to the drafter ("ask them to restart and tell us what they see"), and the reply speaks to the Requester ("Please
    /// restart and tell us what you see"). Only the openings people use are turned round; any other note is passed on as it is.
    /// </summary>
    private static string Addressed(string? hint)
    {
        var text = hint?.Trim() ?? string.Empty;
        if (AskThemTo().Match(text) is { Success: true } ask)
        {
            return $"please {ToYou(ask.Groups["rest"].Value)}";
        }

        if (AskFor().Match(text) is { Success: true } thing)
        {
            return $"please send us {ToYou(thing.Groups["rest"].Value)}";
        }

        return TellThem().Match(text) is { Success: true } tell ? ToYou(tell.Groups["rest"].Value) : text;
    }

    private static string ToYou(string text) =>
        Third().Replace(text, match => match.Value.ToLowerInvariant() switch
        {
            "their" => "your",
            "theirs" => "yours",
            "themselves" => "yourself",
            _ => "you",
        });

    [GeneratedRegex(@"^(?:please\s+)?(?:ask|remind|tell)\s+(?:them|the\s+requester)\s+to\s+(?<rest>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex AskThemTo();

    [GeneratedRegex(@"^(?:please\s+)?ask\s+(?:(?:them|the\s+requester)\s+)?for\s+(?<rest>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex AskFor();

    [GeneratedRegex(@"^(?:please\s+)?(?:tell\s+(?:them|the\s+requester)|say)\s+(?:that\s+)?(?<rest>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex TellThem();

    [GeneratedRegex(@"\b(?:they|them|their|theirs|themselves)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Third();

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
