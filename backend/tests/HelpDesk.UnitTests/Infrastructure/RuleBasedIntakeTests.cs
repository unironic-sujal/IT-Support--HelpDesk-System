using HelpDesk.Api.Data.Seed;
using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class RuleBasedIntakeTests
{
    private const int Hardware = 1;
    private const int Software = 2;
    private const int Network = 3;
    private const int Outage = 4;
    private const int Access = 5;
    private const int Password = 6;
    private const int Vpn = 7;
    private const int Email = 8;
    private const int Printer = 9;

    private static readonly DateOnly Today = new(2026, 12, 14);

    private static readonly IntakeSubCategory[] Catalog = SeedData.SubCategories
        .Select(item => new IntakeSubCategory(item.Id, item.Name, item.Description, item.AssetTagRule, item.DeviceTypeRule, item.RequiresTargetSystem, item.RequiresVpnDetails))
        .ToArray();

    private static IntakeMessage User(string text) => new(true, text);

    private static IntakeMessage Bot(string field) => new(false, IntakeQuestions.Ask(field, Today, true));

    private static IntakeTurn Run(params IntakeMessage[] messages) =>
        new RuleBasedAiProvider().IntakeTurnAsync(new IntakeRequest(messages, Catalog, Today), CancellationToken.None).GetAwaiter().GetResult();

    [Theory]
    [InlineData("My laptop will not boot after the update.", Hardware)]
    [InlineData("Please install Visual Studio on my machine", Software)]
    [InlineData("The wifi keeps dropping at my desk", Network)]
    [InlineData("The whole office has no internet and the server is unreachable.", Outage)]
    [InlineData("I need access to the finance shared folder.", Access)]
    [InlineData("I forgot my password and I am locked out.", Password)]
    [InlineData("I need VPN access for the client project", Vpn)]
    [InlineData("Outlook keeps crashing when I open the calendar", Email)]
    [InlineData("The printer on the second floor is jammed", Printer)]
    [InlineData("My laptop will not boot after the update, mail me when it is fixed", Hardware)]
    [InlineData("The wifi is down in my area", Network)]
    [InlineData("My password does not work any more", Password)]
    [InlineData("The server is down and nobody can work", Outage)]
    [InlineData("Can I get permission to use the shared drive", Access)]
    [InlineData("I cannot connect to the office VPN from home.", Network)]
    [InlineData("The VPN keeps disconnecting", Network)]
    [InlineData("My old VPN does not work any more, I need VPN access for a project", Vpn)]
    [InlineData("I want to extend my VPN", Vpn)]
    [InlineData("My account is locked", Password)]
    [InlineData("Nobody on our floor can reach the file server", Outage)]
    public void The_sub_category_is_the_one_whose_name_fits_what_was_written(string text, int expected)
    {
        Assert.Equal(expected, Run(User(text)).SubCategoryId);
    }

    [Fact]
    public void Nothing_that_fits_gives_no_sub_category_and_a_question_for_more()
    {
        var turn = Run(User("hello there"));

        Assert.Null(turn.SubCategoryId);
        Assert.StartsWith("Can you tell me a bit more", turn.Reply);
    }

    [Fact]
    public void The_first_message_of_a_new_chat_asks_what_is_going_wrong()
    {
        var turn = Run(User("hi"));

        Assert.Null(turn.SubCategoryId);
        Assert.Contains("a bit more", turn.Reply);
    }

    [Fact]
    public void A_hardware_problem_names_the_device_and_asks_for_the_asset_tag()
    {
        var turn = Run(User("My laptop will not boot after the update."));

        Assert.Equal(Hardware, turn.SubCategoryId);
        Assert.Equal("Laptop", turn.DeviceType);
        Assert.Null(turn.AssetTag);
        Assert.Equal("My laptop will not boot after the update", turn.Title);
        Assert.Equal("My laptop will not boot after the update.", turn.Description);
        Assert.StartsWith("What is the asset tag", turn.Reply);
    }

    [Fact]
    public void The_asset_tag_the_redaction_found_is_the_answer_and_the_chat_is_done()
    {
        var turn = Run(
            User("My laptop will not boot after the update."),
            Bot(IntakeFields.AssetTag),
            User("It is [ASSET_1]"));

        Assert.Equal("[ASSET_1]", turn.AssetTag);
        Assert.Equal("Thank you, I have what I need.", turn.Reply);
    }

    [Fact]
    public void A_tag_typed_in_a_shape_the_redaction_does_not_know_is_still_taken_when_it_has_a_digit()
    {
        var accepted = Run(User("My laptop will not boot after the update."), Bot(IntakeFields.AssetTag), User("A1B2C3"));
        var refused = Run(User("My laptop will not boot after the update."), Bot(IntakeFields.AssetTag), User("dunno"));

        Assert.Equal("A1B2C3", accepted.AssetTag);
        Assert.Null(refused.AssetTag);
    }

    [Fact]
    public void An_answer_about_the_device_type_does_not_change_the_sub_category_or_the_description()
    {
        var turn = Run(
            User("It will not switch on"),
            Bot(IntakeFields.SubCategory),
            User("My notebook computer, the screen stays black"),
            Bot(IntakeFields.AssetTag),
            User("[ASSET_1]"));

        Assert.Equal(Hardware, turn.SubCategoryId);
        Assert.Equal("Laptop", turn.DeviceType);
        Assert.DoesNotContain("[ASSET_1]", turn.Description);
    }

    [Fact]
    public void A_device_type_is_asked_when_the_problem_does_not_say_it_and_other_is_accepted()
    {
        var asked = Run(User("Something is broken with my hardware [ASSET_1]"));
        var answered = Run(User("Something is broken with my hardware [ASSET_1]"), Bot(IntakeFields.DeviceType), User("other"));

        Assert.Equal(Hardware, asked.SubCategoryId);
        Assert.StartsWith("What kind of device", asked.Reply);
        Assert.Equal("Other", answered.DeviceType);
    }

    [Fact]
    public void A_password_problem_needs_nothing_more()
    {
        var turn = Run(User("I forgot my password and I am locked out."));

        Assert.Equal(Password, turn.SubCategoryId);
        Assert.Equal("Thank you, I have what I need.", turn.Reply);
    }

    [Fact]
    public void An_access_request_asks_for_the_system_and_takes_the_answer()
    {
        var asked = Run(User("I need access to a shared folder."));
        var answered = Run(User("I need access to a shared folder."), Bot(IntakeFields.TargetSystem), User("Finance share"));

        Assert.Equal(Access, asked.SubCategoryId);
        Assert.StartsWith("Which system or application", asked.Reply);
        Assert.Equal("Finance share", answered.TargetSystem);
        Assert.Equal("Thank you, I have what I need.", answered.Reply);
    }

    [Theory]
    [InlineData("I need access to the finance shared folder.", "Finance shared folder")]
    [InlineData("Please give me access to Salesforce for the new project", "Salesforce")]
    [InlineData("I need a new account for the payroll system", "Payroll system")]
    public void A_system_the_person_already_named_is_not_asked_for_again(string text, string expected)
    {
        var turn = Run(User(text));

        Assert.Equal(Access, turn.SubCategoryId);
        Assert.Equal(expected, turn.TargetSystem);
        Assert.Equal("Thank you, I have what I need.", turn.Reply);
    }

    [Theory]
    [InlineData("I need access to the system")]
    [InlineData("I need access to a new application")]
    [InlineData("I need account access")]
    public void A_name_that_does_not_say_which_system_is_asked_for(string text)
    {
        var turn = Run(User(text));

        Assert.Null(turn.TargetSystem);
        Assert.StartsWith("Which system or application", turn.Reply);
    }

    [Fact]
    public void A_vpn_reason_given_at_the_start_is_used_and_a_short_one_is_not()
    {
        var given = Run(User("I need VPN access for 2 months from tomorrow because I work at the client site."));
        var tooShort = Run(User("I need VPN access for 2 months from tomorrow because work"));

        Assert.Equal("I work at the client site", given.VpnReason);
        Assert.Equal("Thank you, I have what I need.", given.Reply);
        Assert.Null(tooShort.VpnReason);
    }

    [Fact]
    public void A_vpn_request_reads_the_dates_and_months_it_was_given_and_asks_for_the_reason()
    {
        var turn = Run(User("I need VPN access for 3 months starting 21 Dec"));

        Assert.Equal(Vpn, turn.SubCategoryId);
        Assert.Equal("2026-12-21", turn.VpnStartDate);
        Assert.Equal(3, turn.VpnMonths);
        Assert.Null(turn.VpnReason);
        Assert.StartsWith("What will you work on", turn.Reply);
    }

    [Fact]
    public void A_vpn_chat_asks_for_each_detail_in_turn_and_finishes()
    {
        var turn = Run(
            User("I need VPN access"),
            Bot(IntakeFields.VpnStartDate),
            User("tomorrow"),
            Bot(IntakeFields.VpnDurationMonths),
            User("two months"),
            Bot(IntakeFields.VpnReason),
            User("To work on the client migration project on site."));

        Assert.Equal("2026-12-15", turn.VpnStartDate);
        Assert.Equal(2, turn.VpnMonths);
        Assert.Equal("To work on the client migration project on site.", turn.VpnReason);
        Assert.Equal("Thank you, I have what I need.", turn.Reply);
    }

    [Theory]
    [InlineData("today", "2026-12-14")]
    [InlineData("tomorrow", "2026-12-15")]
    [InlineData("2026-12-25", "2026-12-25")]
    [InlineData("25th December", "2026-12-25")]
    [InlineData("Dec 28", "2026-12-28")]
    [InlineData("Jan 5", "2027-01-05")]
    [InlineData("1 Dec", "2027-12-01")]
    [InlineData("1 Dec 2025", "2025-12-01")]
    [InlineData("next Friday", "2026-12-18")]
    [InlineData("Monday", "2026-12-21")]
    [InlineData("Monday 28 December", "2026-12-28")]
    public void A_start_date_is_understood_in_the_ways_people_write_it(string answer, string expected)
    {
        var turn = Run(User("I need VPN access"), Bot(IntakeFields.VpnStartDate), User(answer));

        Assert.Equal(expected, turn.VpnStartDate);
    }

    [Theory]
    [InlineData("not sure")]
    [InlineData("31 Feb")]
    [InlineData("soon")]
    public void A_start_date_that_cannot_be_read_is_asked_again(string answer)
    {
        var turn = Run(User("I need VPN access"), Bot(IntakeFields.VpnStartDate), User(answer));

        Assert.Null(turn.VpnStartDate);
        Assert.StartsWith("On what date", turn.Reply);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("three", 3)]
    [InlineData("2 months please", 2)]
    public void Months_from_one_to_three_are_taken(string answer, int expected)
    {
        var turn = Run(User("I need VPN access"), Bot(IntakeFields.VpnDurationMonths), User(answer));

        Assert.Equal(expected, turn.VpnMonths);
    }

    [Theory]
    [InlineData("6 months")]
    [InlineData("a year")]
    [InlineData("12")]
    public void Months_outside_the_limit_are_not_taken(string answer)
    {
        var turn = Run(User("I need VPN access"), Bot(IntakeFields.VpnDurationMonths), User(answer));

        Assert.Null(turn.VpnMonths);
    }

    [Fact]
    public void A_reason_that_is_too_short_is_asked_again()
    {
        var turn = Run(User("I need VPN access for 3 months from 21 Dec"), Bot(IntakeFields.VpnReason), User("work"));

        Assert.Null(turn.VpnReason);
        Assert.StartsWith("What will you work on", turn.Reply);
    }

    [Fact]
    public void After_two_unanswered_questions_it_stops_asking_and_hands_over_to_the_form()
    {
        var turn = Run(
            User("My laptop will not boot after the update."),
            Bot(IntakeFields.AssetTag),
            User("dunno"),
            Bot(IntakeFields.AssetTag),
            User("no idea"));

        Assert.Null(turn.AssetTag);
        Assert.Contains("continue in the form", turn.Reply);
    }

    [Fact]
    public void It_gives_up_on_a_sub_category_after_two_questions_too()
    {
        var turn = Run(
            User("hello there"),
            Bot(IntakeFields.SubCategory),
            User("still nothing"),
            Bot(IntakeFields.SubCategory),
            User("hmm"));

        Assert.Null(turn.SubCategoryId);
        Assert.Contains("continue in the form", turn.Reply);
    }

    [Fact]
    public void The_title_is_the_first_sentence_and_the_description_holds_everything_the_person_said_about_the_problem()
    {
        var turn = Run(User("my laptop will not boot. it shows a black screen"), Bot(IntakeFields.SubCategory), User("It started after the update."));

        Assert.Equal("My laptop will not boot", turn.Title);
        Assert.Equal("my laptop will not boot. it shows a black screen It started after the update.", turn.Description);
    }

    [Fact]
    public void A_very_short_first_sentence_does_not_become_a_title_on_its_own()
    {
        var turn = Run(User("Hi. My laptop will not boot after the update"));

        Assert.Equal("Hi. My laptop will not boot after the update", turn.Title);
    }

    [Fact]
    public void A_description_that_is_too_short_is_asked_for()
    {
        var turn = Run(User("vpn"));

        Assert.Equal(Vpn, turn.SubCategoryId);
        Assert.StartsWith("Can you add a little more detail", turn.Reply);
    }

    [Fact]
    public void Placeholders_are_not_read_as_words_when_choosing_the_sub_category()
    {
        var turn = Run(User("[EMAIL_1] [ASSET_1] [NAME_1] hello"));

        Assert.Null(turn.SubCategoryId);
    }

    [Fact]
    public void Fields_a_sub_category_does_not_use_stay_empty()
    {
        var turn = Run(User("I forgot my password on [ASSET_1] and my laptop"));

        Assert.Equal(Password, turn.SubCategoryId);
        Assert.Null(turn.AssetTag);
        Assert.Null(turn.DeviceType);
        Assert.Null(turn.VpnStartDate);
    }
}
