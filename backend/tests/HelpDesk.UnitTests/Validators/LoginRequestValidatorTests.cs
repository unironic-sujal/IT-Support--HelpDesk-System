using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class LoginRequestValidatorTests
{
    private readonly LoginRequestValidator sut = new();

    [Fact]
    public void Empty_email_and_password_are_rejected_with_field_errors()
    {
        var result = sut.Validate(new LoginRequest(string.Empty, string.Empty));

        Assert.Contains(result.Errors, e => e.PropertyName == "Email");
        Assert.Contains(result.Errors, e => e.PropertyName == "Password");
    }

    [Fact]
    public void Malformed_email_is_rejected()
    {
        var result = sut.Validate(new LoginRequest("not-an-email", "secret"));

        Assert.Contains(result.Errors, e => e.PropertyName == "Email");
    }

    [Fact]
    public void Valid_input_passes()
    {
        Assert.True(sut.Validate(new LoginRequest("ravi@helpdesk.local", "secret")).IsValid);
    }
}
