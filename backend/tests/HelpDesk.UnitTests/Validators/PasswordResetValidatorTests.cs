using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class PasswordResetValidatorTests
{
    private readonly ForgotPasswordRequestValidator forgot = new();
    private readonly ResetPasswordRequestValidator reset = new();

    [Fact]
    public void An_email_address_is_fine()
    {
        Assert.True(forgot.Validate(new ForgotPasswordRequest("ravi@helpdesk.local")).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-address")]
    public void Something_that_is_not_an_address_is_refused(string email)
    {
        var result = forgot.Validate(new ForgotPasswordRequest(email));

        Assert.Contains(result.Errors, error => error.PropertyName == "Email");
    }

    [Fact]
    public void An_overlong_address_is_refused()
    {
        Assert.False(forgot.Validate(new ForgotPasswordRequest(new string('a', 250) + "@helpdesk.local")).IsValid);
    }

    [Fact]
    public void A_token_and_a_strong_password_are_fine()
    {
        Assert.True(reset.Validate(new ResetPasswordRequest(new string('a', 43), "Fresh_Pass_2@")).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Sh1!")]
    [InlineData("alllowercase1!")]
    [InlineData("ALLUPPERCASE1!")]
    [InlineData("NoDigitsHere!")]
    [InlineData("NoSymbols12345")]
    public void A_weak_password_is_refused(string weak)
    {
        var result = reset.Validate(new ResetPasswordRequest(new string('a', 43), weak));

        Assert.Contains(result.Errors, error => error.PropertyName == "NewPassword");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_token_is_refused(string token)
    {
        var result = reset.Validate(new ResetPasswordRequest(token, "Fresh_Pass_2@"));

        Assert.Contains(result.Errors, error => error.PropertyName == "Token");
    }

    [Fact]
    public void An_overlong_token_is_refused_before_it_is_looked_up()
    {
        var result = reset.Validate(new ResetPasswordRequest(new string('a', 129), "Fresh_Pass_2@"));

        Assert.Contains(result.Errors, error => error.PropertyName == "Token");
    }
}
