using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiRedactionSessionTests
{
    private static readonly string[] Directory = ["Ravi Requester", "Sam Assignee", "Al"];

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Nothing_in_gives_nothing_out(string? input, string expected) =>
        Assert.Equal(expected, new AiRedactionSession().Redact(input));

    [Fact]
    public void Plain_text_is_left_alone()
    {
        var session = new AiRedactionSession(Directory);

        Assert.Equal("My laptop will not boot after the update. Error 1603 on Wi-Fi at 10:30:45.", session.Redact("My laptop will not boot after the update. Error 1603 on Wi-Fi at 10:30:45."));
        Assert.Equal(0, session.Count);
    }

    [Fact]
    public void An_email_address_becomes_a_placeholder_and_the_same_address_gets_the_same_one()
    {
        var session = new AiRedactionSession();

        var text = session.Redact("Mail ravi@example.com or priya@example.com, not RAVI@example.com again.");

        Assert.Equal("Mail [EMAIL_1] or [EMAIL_2], not [EMAIL_1] again.", text);
    }

    [Fact]
    public void An_address_is_taken_whole_even_when_it_holds_an_email_or_a_token()
    {
        var session = new AiRedactionSession();

        var text = session.Redact("See https://portal.example.com/reset?token=abc123&user=ravi@example.com and www.example.org/a.");

        Assert.Equal("See [URL_1] and [URL_2]", text.TrimEnd('.'));
        Assert.DoesNotContain("example", text);
    }

    [Theory]
    [InlineData("The printer is at 10.0.12.7 now", "The printer is at [IP_1] now")]
    [InlineData("Gateway 192.168.1.1.", "Gateway [IP_1].")]
    [InlineData("Try fe80::1ff:fe23:4567:890a please", "Try [IP_1] please")]
    [InlineData("Address 2001:db8:85a3:8d3:1319:8a2e:370:7348 is down", "Address [IP_1] is down")]
    public void IP_addresses_are_replaced(string input, string expected) => Assert.Equal(expected, new AiRedactionSession().Redact(input));

    [Theory]
    [InlineData("Build 999.1.1.1 failed")]
    [InlineData("Version 1.2.3 is out")]
    [InlineData("Step 1.2.3.4.5 of the guide")]
    [InlineData("It happened at 10:30:45 sharp")]
    public void Things_that_only_look_like_addresses_are_left_alone(string input) => Assert.Equal(input, new AiRedactionSession().Redact(input));

    [Theory]
    [InlineData("Asset LT-4521 will not boot", "Asset [ASSET_1] will not boot")]
    [InlineData("asset lt4521 is slow", "asset [ASSET_1] is slow")]
    [InlineData("tag DSK-0099-12 broke", "tag [ASSET_1] broke")]
    [InlineData("PC12345 and LT-4521", "[ASSET_1] and [ASSET_2]")]
    public void Asset_tags_are_replaced(string input, string expected) => Assert.Equal(expected, new AiRedactionSession().Redact(input));

    [Theory]
    [InlineData("Call +91 98765 43210 now", "Call [PHONE_1] now")]
    [InlineData("Call (555) 123-4567 now", "Call [PHONE_1] now")]
    [InlineData("Call 555.123.4567 now", "Call [PHONE_1] now")]
    public void Phone_numbers_are_replaced(string input, string expected) => Assert.Equal(expected, new AiRedactionSession().Redact(input));

    [Theory]
    [InlineData("Start 2026-12-14 for 3 months")]
    [InlineData("From 1 Dec to 28 Feb")]
    [InlineData("Room 4-12 on floor 3")]
    public void Dates_and_short_numbers_are_not_phone_numbers(string input) => Assert.Equal(input, new AiRedactionSession().Redact(input));

    [Fact]
    public void A_long_number_is_replaced_and_a_short_one_is_kept()
    {
        Assert.Equal("Employee [NUMBER_1], error 1603", new AiRedactionSession().Redact("Employee 4400123, error 1603"));
    }

    [Fact]
    public void People_in_the_directory_are_replaced_in_any_letter_case_and_only_as_whole_names()
    {
        var session = new AiRedactionSession(Directory);

        var text = session.Redact("ravi requester asked SAM ASSIGNEE; Sam Assigneeship is a word and Al is too short to hide.");

        Assert.Equal("[NAME_1] asked [NAME_2]; Sam Assigneeship is a word and Al is too short to hide.", text);
    }

    [Fact]
    public void Hidden_characters_cannot_be_used_to_dodge_the_patterns()
    {
        var session = new AiRedactionSession(Directory);

        var text = session.Redact("write to ra​vi@exam⁠ple.com about Ravi​ Requester");

        Assert.Equal("write to [EMAIL_1] about [NAME_1]", text);
    }

    [Fact]
    public void The_numbering_carries_over_between_calls_of_the_same_session()
    {
        var session = new AiRedactionSession();

        var first = session.Redact("mail a@example.com");
        var second = session.Redact("also b@example.com and a@example.com");

        Assert.Equal("mail [EMAIL_1]", first);
        Assert.Equal("also [EMAIL_2] and [EMAIL_1]", second);
        Assert.Equal(2, session.Count);
    }

    [Fact]
    public void Restoring_gives_back_the_original_words_even_when_the_model_changes_the_letter_case()
    {
        var session = new AiRedactionSession(Directory);
        session.Redact("Ravi Requester at LT-4521 mail ravi@example.com");

        Assert.Equal("Laptop LT-4521 for Ravi Requester (ravi@example.com)", session.Restore("Laptop [asset_1] for [NAME_1] ([Email_1])"));
    }

    [Fact]
    public void A_placeholder_the_session_never_made_is_removed()
    {
        var session = new AiRedactionSession();
        session.Redact("mail a@example.com");

        Assert.Equal("Reach  and a@example.com", session.Restore("Reach [EMAIL_7] and [EMAIL_1]"));
        Assert.Equal(string.Empty, session.Restore(null));
        Assert.Equal(string.Empty, session.Restore(string.Empty));
    }

    [Fact]
    public void The_length_is_capped_before_anything_else()
    {
        var session = new AiRedactionSession();

        Assert.Equal(20, session.Redact(new string('x', 500), 20).Length);
    }
}
