using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class ThreadTemplatesTests
{
    private static ThreadRequest Thread(params ThreadMessage[] messages) =>
        new("Laptop will not boot", "Black screen after the update.", "In Progress", "Hardware", messages);

    private static ThreadMessage Message(ThreadVoice voice, string text, string when = "2026-12-01 09:00") => new(voice, when, text);

    [Fact]
    public void The_catch_up_counts_who_wrote_and_quotes_the_last_message_and_gives_the_status()
    {
        var lines = ThreadTemplates.CatchUp(Thread(
            Message(ThreadVoice.Requester, "It still does not boot."),
            Message(ThreadVoice.Support, "Please hold the power button for 20 seconds."),
            Message(ThreadVoice.InternalNote, "Probably the battery."),
            Message(ThreadVoice.Requester, "Done, no change.", "2026-12-02 10:30")));

        Assert.Equal(
            [
                "4 messages so far: 2 from the requester, 1 from support, 1 internal note.",
                "Last message (the requester, 2026-12-02 10:30): Done, no change.",
                "Status: In Progress.",
            ],
            lines);
    }

    [Fact]
    public void A_single_message_is_not_plural_and_an_internal_note_last_says_so()
    {
        var lines = ThreadTemplates.CatchUp(Thread(Message(ThreadVoice.InternalNote, "Waiting for the part.")));

        Assert.Equal("1 message so far: 0 from the requester, 0 from support, 1 internal note.", lines[0]);
        Assert.Equal("Last message (an internal note, 2026-12-01 09:00): Waiting for the part.", lines[1]);
    }

    [Fact]
    public void A_long_last_message_is_cut_on_one_line()
    {
        var lines = ThreadTemplates.CatchUp(Thread(Message(ThreadVoice.Support, new string('a', 400) + "\nsecond line")));

        Assert.DoesNotContain('\n', lines[1]);
        Assert.EndsWith("...", lines[1]);
        Assert.True(lines[1].Length < 220);
    }

    [Fact]
    public void Without_a_note_the_reply_is_a_plain_thank_you() =>
        Assert.Equal(ThreadTemplates.GenericReply, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Thread(), null)));

    [Theory]
    [InlineData("please restart and tell me if it helps", "Thanks for your request. Please restart and tell me if it helps.")]
    [InlineData("Is the light on?", "Thanks for your request. Is the light on?")]
    [InlineData("  Done!  ", "Thanks for your request. Done!")]
    public void With_a_note_the_reply_passes_it_on_as_a_sentence(string hint, string expected) =>
        Assert.Equal(expected, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Thread(), hint)));

    [Theory]
    [InlineData("ask them to restart and tell us what they see", "Please restart and tell us what you see.")]
    [InlineData("Ask the requester to bring their laptop", "Please bring your laptop.")]
    [InlineData("ask for the asset tag", "Please send us the asset tag.")]
    [InlineData("tell them that their laptop is ready", "Your laptop is ready.")]
    [InlineData("say we have ordered the part", "We have ordered the part.")]
    [InlineData("the part arrives on Friday", "The part arrives on Friday.")]
    public void A_note_written_to_the_drafter_is_turned_into_words_for_the_requester(string hint, string expected) =>
        Assert.Equal("Thanks for your request. " + expected, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Thread(), hint)));

    private static ThreadRequest Standing(ThreadMoment moment, params ThreadMessage[] messages) =>
        Thread(messages) with { Facts = new ThreadFacts(moment, "support") };

    [Theory]
    [InlineData(ThreadMoment.NotStarted, "Thanks for your request.")]
    [InlineData(ThreadMoment.InProgress, "Thanks for your request.")]
    [InlineData(ThreadMoment.RequesterWrote, "Thanks for your message.")]
    [InlineData(ThreadMoment.Reopened, "Thanks for letting us know that this is not fixed yet.")]
    [InlineData(ThreadMoment.AskedForInformation, "We still need some information from you")]
    [InlineData(ThreadMoment.Answered, "Thanks for the information.")]
    [InlineData(ThreadMoment.WaitingForApproval, "Your request is waiting for an approval.")]
    [InlineData(ThreadMoment.WaitingForThirdParty, "Your request is on hold while we wait for a third party.")]
    [InlineData(ThreadMoment.Resolved, "This request is resolved.")]
    [InlineData(ThreadMoment.WroteAfterResolved, "Thanks for your message. If this is not fixed, you can reopen")]
    [InlineData(ThreadMoment.ClosedByRejection, "This request was closed because its approval was rejected")]
    public void Without_a_note_the_reply_fits_where_the_request_stands(ThreadMoment moment, string start) =>
        Assert.StartsWith(start, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Standing(moment), null)));

    [Fact]
    public void A_request_support_has_already_written_on_is_not_thanked_for_again()
    {
        var thread = Standing(ThreadMoment.InProgress, Message(ThreadVoice.Support, "I ordered the part."));

        Assert.StartsWith("I am still working on your request", ThreadTemplates.ReplyDraft(new ReplyDraftRequest(thread, null)));
        Assert.Equal("The part is here.", ThreadTemplates.ReplyDraft(new ReplyDraftRequest(thread, "the part is here")));
        Assert.Equal("Thanks for the information. We will order it.", ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Standing(ThreadMoment.Answered), "we will order it")));
    }

    [Fact]
    public void The_catch_up_says_what_the_last_message_was_whose_turn_it_is_and_what_staff_should_not_miss()
    {
        var thread = Thread(Message(ThreadVoice.Requester, "It is broken again.") with { About = AiWords.About(CommentKind.Reopening, null) }) with
        {
            Facts = new ThreadFacts(ThreadMoment.Reopened, "support (it was reopened and nobody has replied yet)", 2, "I am on leave."),
        };

        var lines = ThreadTemplates.CatchUp(thread);

        Assert.Equal("Last message (the requester, why it was reopened, 2026-12-01 09:00): It is broken again.", lines[1]);
        Assert.Equal("Status: In Progress. Waiting on: support (it was reopened and nobody has replied yet). Reopened 2 times. The Assignee asks for someone else to take it.", lines[2]);
        Assert.Equal(3, lines.Count);
    }

    [Theory]
    [InlineData(CommentKind.Approval, "note with the approval")]
    [InlineData(CommentKind.Rejection, "why the approval was rejected")]
    public void The_words_of_an_approver_are_not_put_down_to_support(CommentKind kind, string about)
    {
        var lines = ThreadTemplates.CatchUp(Thread(Message(ThreadVoice.Support, "Fine by me.") with { About = AiWords.About(kind, null) }));

        Assert.StartsWith($"Last message (the approver, {about}, ", lines[1]);
    }

    [Fact]
    public void A_blank_note_is_the_same_as_none() =>
        Assert.Equal(ThreadTemplates.GenericReply, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Thread(), "   ")));
}
