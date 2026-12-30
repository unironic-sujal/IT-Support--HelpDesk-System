using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiWordsTests
{
    private static string Say(HistoryEventType type, string? from = null, string? to = null, string? reason = null) =>
        AiWords.Event(new RequestHistory { EventType = type, OldValue = from, NewValue = to, Reason = reason }, (text, _) => text ?? string.Empty);

    [Theory]
    [InlineData(CommentKind.Reply, null, null)]
    [InlineData(CommentKind.OnHold, HoldReason.Information, "asked for information when putting it on hold")]
    [InlineData(CommentKind.OnHold, HoldReason.ThirdParty, "put it on hold for a third party")]
    [InlineData(CommentKind.OnHold, HoldReason.Approval, "put it on hold to ask for approval")]
    [InlineData(CommentKind.Resolution, null, "how it was resolved")]
    [InlineData(CommentKind.Rejection, null, "why the approval was rejected")]
    [InlineData(CommentKind.Approval, null, "note with the approval")]
    [InlineData(CommentKind.Reopening, null, "why it was reopened")]
    public void A_message_says_what_it_went_with(CommentKind kind, HoldReason? hold, string? expected) =>
        Assert.Equal(expected, AiWords.About(kind, hold));

    [Theory]
    [InlineData("New", "InProgress", null, "work started")]
    [InlineData("InProgress", "BlockedWaitingForApproval", "Information", "put on hold, waiting for information from the requester")]
    [InlineData("InProgress", "BlockedWaitingForApproval", "ThirdParty", "put on hold, waiting for a third party")]
    [InlineData("New", "BlockedWaitingForApproval", "Approval", "put on hold, waiting for approval")]
    [InlineData("BlockedWaitingForApproval", "InProgress", null, "work resumed")]
    [InlineData("BlockedWaitingForApproval", "New", "Approved", "back in the queue as New (Approved)")]
    [InlineData("InProgress", "Resolved", null, "resolved")]
    [InlineData("BlockedWaitingForApproval", "Resolved", "Rejected by the approver", "resolved (Rejected by the approver)")]
    public void A_change_of_status_never_shows_a_code(string from, string to, string? reason, string expected) =>
        Assert.Equal(expected, Say(HistoryEventType.StatusChanged, from, to, reason));

    [Fact]
    public void Other_events_are_words_with_their_values_and_reason()
    {
        Assert.Equal("priority changed from Low to High (Blocks the team)", Say(HistoryEventType.PriorityChanged, "Low", "High", "Blocks the team"));
        Assert.Equal("assigned to Sam (Assigned automatically)", Say(HistoryEventType.Assigned, null, "Sam", "Assigned automatically"));
        Assert.Equal("reassigned from Sam to Neha", Say(HistoryEventType.Assigned, "Sam", "Neha"));
        Assert.Equal("approval requested from Meera", Say(HistoryEventType.ApprovalRequested, null, "Meera"));
        Assert.Equal("rated 4 of 5", Say(HistoryEventType.Rated, null, "4"));
        Assert.Equal("rating changed from 2 to 4 of 5", Say(HistoryEventType.Rated, "2", "4"));
        Assert.Equal("file removed: log.txt (Added by Ravi)", Say(HistoryEventType.AttachmentRemoved, "log.txt", null, "Added by Ravi"));
        Assert.Equal("the Assignee asked for it to go to someone else (On leave)", Say(HistoryEventType.ReassignAsked, reason: "On leave"));
    }

    [Fact]
    public void Every_event_has_words_of_its_own()
    {
        foreach (var type in Enum.GetValues<HistoryEventType>())
        {
            Assert.NotEqual(type.ToString(), Say(type, "a", "b"));
        }
    }

    [Fact]
    public void Everything_a_person_wrote_is_redacted()
    {
        var words = AiWords.Event(
            new RequestHistory { EventType = HistoryEventType.PriorityChanged, OldValue = "Low", NewValue = "High", Reason = "Call ravi@example.com" },
            new AiRedactionSession([]).Redact);

        Assert.DoesNotContain("ravi@example.com", words, StringComparison.Ordinal);
    }
}
