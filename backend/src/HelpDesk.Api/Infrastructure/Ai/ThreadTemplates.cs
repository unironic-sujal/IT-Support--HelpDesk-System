using System.Globalization;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The wording used without a model, and when a model's answer cannot be used: a catch-up made of counts and the last message,
/// and a reply that thanks the Requester and passes on what the member of staff wrote. Both are made only from the thread given.
/// </summary>
public static class ThreadTemplates
{
    private const int LastMessageLength = 150;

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
            var who = last.Voice switch
            {
                ThreadVoice.Requester => "the requester",
                ThreadVoice.Support => "support",
                _ => "an internal note",
            };
            var text = last.Text.Replace('\n', ' ');
            lines.Add($"Last message ({who}, {last.When}): {(text.Length > LastMessageLength ? text[..LastMessageLength].TrimEnd() + "..." : text)}");
        }

        lines.Add($"Status: {request.Status}.");
        return lines;
    }

    public static string ReplyDraft(ReplyDraftRequest request)
    {
        var hint = request.Hint?.Trim();
        if (string.IsNullOrEmpty(hint))
        {
            return GenericReply;
        }

        var sentence = char.ToUpperInvariant(hint[0]) + hint[1..];
        return $"Thanks for your request. {(sentence[^1] is '.' or '!' or '?' ? sentence : sentence + ".")}";
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
