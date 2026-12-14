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

    [Fact]
    public void A_blank_note_is_the_same_as_none() =>
        Assert.Equal(ThreadTemplates.GenericReply, ThreadTemplates.ReplyDraft(new ReplyDraftRequest(Thread(), "   ")));
}
