using System.Text;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class JwtTokenServiceTests
{
    private const string SigningKey = "0123456789abcdef0123456789abcdef0123456789abcdef";

    private static JwtTokenService CreateSut(DateTimeOffset now)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetInt(SettingKeys.AuthJwtExpiryMinutes)).Returns(60);
        return new JwtTokenService(Options.Create(new JwtOptions { SigningKey = SigningKey }), settings.Object, new FakeTimeProvider(now));
    }

    private static TokenValidationParameters Parameters(string key) => new()
    {
        ValidIssuer = "HelpDesk.Api",
        ValidAudience = "HelpDesk.Web",
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
        ValidateLifetime = false,
    };

    [Fact]
    public async Task Issued_token_carries_the_user_claims_and_expires_after_the_configured_minutes()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var user = new ApplicationUser { Id = 7, Email = "ravi.requester@helpdesk.local", FullName = "Ravi Requester" };

        var token = CreateSut(now).Issue(user, Roles.Requester);

        Assert.Equal(now.AddMinutes(60), token.ExpiresAtUtc);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.AccessToken, Parameters(SigningKey));
        Assert.True(result.IsValid);
        Assert.Equal("7", result.ClaimsIdentity.FindFirst(AppClaims.Subject)?.Value);
        Assert.Equal("Requester", result.ClaimsIdentity.FindFirst(AppClaims.Role)?.Value);
        Assert.Equal("Ravi Requester", result.ClaimsIdentity.FindFirst(AppClaims.Name)?.Value);
    }

    [Fact]
    public async Task Token_checked_with_another_key_is_rejected()
    {
        var user = new ApplicationUser { Id = 7, Email = "ravi.requester@helpdesk.local", FullName = "Ravi Requester" };
        var token = CreateSut(DateTimeOffset.UtcNow).Issue(user, Roles.Requester);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.AccessToken, Parameters(new string('x', 48)));

        Assert.False(result.IsValid);
    }
}
