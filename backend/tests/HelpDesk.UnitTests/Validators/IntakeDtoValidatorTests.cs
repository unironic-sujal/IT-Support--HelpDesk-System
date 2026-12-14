using FluentValidation.TestHelper;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class IntakeDtoValidatorTests
{
    private static readonly IntakeDtoValidator Sut = new();

    private static IntakeMessageDto User(string text = "My laptop will not boot") => new("user", text);

    private static IntakeMessageDto Bot(string text = "Which laptop?") => new("assistant", text);

    [Fact]
    public void A_conversation_that_ends_with_the_users_message_passes() =>
        Sut.TestValidate(new IntakeDto([User(), Bot(), User("A1234")])).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void The_roles_are_case_insensitive() =>
        Sut.TestValidate(new IntakeDto([new("USER", "hello"), new("Assistant", "hi"), new("User", "more")])).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void There_must_be_a_message()
    {
        Sut.TestValidate(new IntakeDto(null!)).ShouldHaveValidationErrorFor(dto => dto.Messages);
        Sut.TestValidate(new IntakeDto([])).ShouldHaveValidationErrorFor(dto => dto.Messages);
    }

    [Fact]
    public void The_last_message_must_be_the_users()
    {
        var result = Sut.TestValidate(new IntakeDto([User(), Bot()]));

        result.ShouldHaveValidationErrorFor(dto => dto.Messages).WithErrorMessage("The last message must be yours.");
    }

    [Fact]
    public void A_conversation_has_at_most_twenty_messages()
    {
        var twentyOne = Enumerable.Range(0, 21).Select(index => index % 2 == 0 ? User() : Bot()).ToList();
        var twenty = Enumerable.Range(0, 20).Select(index => index % 2 == 1 ? User() : Bot()).ToList();

        Sut.TestValidate(new IntakeDto(twentyOne)).ShouldHaveValidationErrorFor(dto => dto.Messages);
        Sut.TestValidate(new IntakeDto(twenty)).ShouldNotHaveValidationErrorFor(dto => dto.Messages);
    }

    [Theory]
    [InlineData("system")]
    [InlineData("")]
    [InlineData("admin")]
    public void A_role_must_be_user_or_assistant(string role) =>
        Assert.False(Sut.Validate(new IntakeDto([new(role, "hello"), User()])).IsValid);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_message_cannot_be_empty(string text) =>
        Assert.False(Sut.Validate(new IntakeDto([User(text)])).IsValid);

    [Fact]
    public void A_message_can_be_a_thousand_characters_and_no_more()
    {
        Assert.True(Sut.Validate(new IntakeDto([User(new string('x', 1000))])).IsValid);
        Assert.False(Sut.Validate(new IntakeDto([User(new string('x', 1001))])).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void An_interaction_id_must_be_positive_when_given(long id) =>
        Sut.TestValidate(new IntakeDto([User()], id)).ShouldHaveValidationErrorFor(dto => dto.InteractionId);

    [Fact]
    public void An_interaction_id_is_optional() =>
        Sut.TestValidate(new IntakeDto([User()], 12)).ShouldNotHaveValidationErrorFor(dto => dto.InteractionId);
}
