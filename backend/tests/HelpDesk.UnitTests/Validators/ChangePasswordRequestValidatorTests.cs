using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class ChangePasswordRequestValidatorTests
{
    private readonly ChangePasswordRequestValidator sut = new();

    private bool Valid(string current, string next) => sut.Validate(new ChangePasswordRequest(current, next)).IsValid;

    [Fact]
    public void A_strong_new_password_that_differs_from_the_current_one_is_fine()
    {
        Assert.True(Valid("Temp_Pass_1!", "Fresh_Pass_2@"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Sh1!")]
    [InlineData("alllowercase1!")]
    [InlineData("ALLUPPERCASE1!")]
    [InlineData("NoDigitsHere!")]
    [InlineData("NoSymbols12345")]
    public void A_weak_new_password_is_refused(string weak)
    {
        var result = sut.Validate(new ChangePasswordRequest("Temp_Pass_1!", weak));

        Assert.Contains(result.Errors, error => error.PropertyName == "NewPassword");
    }

    [Fact]
    public void The_current_password_is_needed()
    {
        var result = sut.Validate(new ChangePasswordRequest(string.Empty, "Fresh_Pass_2@"));

        Assert.Contains(result.Errors, error => error.PropertyName == "CurrentPassword");
    }

    [Fact]
    public void The_new_password_has_to_differ_from_the_current_one()
    {
        var result = sut.Validate(new ChangePasswordRequest("Same_Pass_1!", "Same_Pass_1!"));

        var error = Assert.Single(result.Errors);
        Assert.Equal("NewPassword", error.PropertyName);
        Assert.Contains("different", error.ErrorMessage);
    }

    [Fact]
    public void An_overlong_password_is_refused()
    {
        Assert.False(Valid("Temp_Pass_1!", new string('a', 120) + "A1!aaaaaaaaa"));
    }
}
