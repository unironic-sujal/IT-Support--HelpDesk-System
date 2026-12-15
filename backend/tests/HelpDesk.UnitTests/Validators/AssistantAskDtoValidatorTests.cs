using FluentValidation.TestHelper;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class AssistantAskDtoValidatorTests
{
    private static readonly AssistantAskDtoValidator Sut = new();

    private static AssistantMessageDto Ask(string text = "What needs my first attention?") => new(true, text);

    private static AssistantMessageDto Reply(string text = "Start with the outage.") => new(false, text);

    [Fact]
    public void A_chat_that_ends_with_the_assignees_question_passes() =>
        Sut.TestValidate(new AssistantAskDto([Ask(), Reply(), Ask("and then?")], 330)).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void There_must_be_a_message()
    {
        Sut.TestValidate(new AssistantAskDto(null!)).ShouldHaveValidationErrorFor(dto => dto.Messages);
        Sut.TestValidate(new AssistantAskDto([])).ShouldHaveValidationErrorFor(dto => dto.Messages);
    }

    [Fact]
    public void The_last_message_must_be_the_assignees() =>
        Sut.TestValidate(new AssistantAskDto([Ask(), Reply()])).ShouldHaveValidationErrorFor(dto => dto.Messages).WithErrorMessage("The last message must be yours.");

    [Fact]
    public void A_chat_has_at_most_twenty_messages()
    {
        var messages = Enumerable.Range(0, 21).Select(index => index % 2 == 0 ? Ask() : Reply()).ToList();

        Sut.TestValidate(new AssistantAskDto(messages)).ShouldHaveValidationErrorFor(dto => dto.Messages);
        Sut.TestValidate(new AssistantAskDto(messages.Skip(1).ToList())).ShouldNotHaveValidationErrorFor(dto => dto.Messages);
    }

    [Fact]
    public void A_message_cannot_be_empty_and_a_question_is_limited_to_a_thousand_characters()
    {
        Sut.TestValidate(new AssistantAskDto([Ask("   ")])).ShouldHaveValidationErrorFor("Messages[0].Text");
        Assert.False(Sut.TestValidate(new AssistantAskDto([Ask(new string('a', 1001))])).IsValid);
        Sut.TestValidate(new AssistantAskDto([Ask(new string('a', 1000))])).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void An_answer_the_chat_is_sent_back_may_be_longer_than_a_question()
    {
        Sut.TestValidate(new AssistantAskDto([Ask(), Reply(new string('a', 2500)), Ask()])).ShouldNotHaveAnyValidationErrors();
        Assert.False(Sut.TestValidate(new AssistantAskDto([Ask(), Reply(new string('a', 2501)), Ask()])).IsValid);
    }

    [Theory]
    [InlineData(-841)]
    [InlineData(841)]
    public void A_time_zone_outside_the_real_range_is_refused(int offset) =>
        Sut.TestValidate(new AssistantAskDto([Ask()], offset)).ShouldHaveValidationErrorFor(dto => dto.UtcOffsetMinutes);
}
