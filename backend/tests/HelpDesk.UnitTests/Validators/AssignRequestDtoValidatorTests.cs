using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class AssignRequestDtoValidatorTests
{
    private readonly AssignRequestDtoValidator sut = new();

    [Fact]
    public void An_assignment_without_a_suggestion_is_fine()
    {
        Assert.True(sut.Validate(new AssignRequestDto(3, null)).IsValid);
    }

    [Fact]
    public void An_assignment_that_followed_a_suggestion_carries_its_id()
    {
        Assert.True(sut.Validate(new AssignRequestDto(3, null, 12)).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void A_suggestion_id_must_be_positive(long id)
    {
        var result = sut.Validate(new AssignRequestDto(3, null, id));

        Assert.Contains(result.Errors, error => error.PropertyName == "SuggestionInteractionId");
    }

    [Fact]
    public void An_assignee_is_still_required()
    {
        Assert.Contains(sut.Validate(new AssignRequestDto(0, null)).Errors, error => error.PropertyName == "AssigneeId");
    }
}
