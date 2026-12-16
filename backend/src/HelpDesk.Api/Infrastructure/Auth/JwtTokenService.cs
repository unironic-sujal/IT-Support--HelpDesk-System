using System.Globalization;
using System.Security.Claims;
using System.Text;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Services;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HelpDesk.Api.Infrastructure.Auth;

public sealed record IssuedToken(string AccessToken, DateTimeOffset ExpiresAtUtc);

public interface IJwtTokenService
{
    IssuedToken Issue(ApplicationUser user, string role);
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, ISettingsService settings, TimeProvider clock)
    : IJwtTokenService
{
    public IssuedToken Issue(ApplicationUser user, string role)
    {
        var jwt = options.Value;
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(settings.GetInt(SettingKeys.AuthJwtExpiryMinutes));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(new Claim[]
            {
                new(AppClaims.Subject, user.Id.ToString(CultureInfo.InvariantCulture)),
                new(AppClaims.Email, user.Email!),
                new(AppClaims.Name, user.FullName),
                new(AppClaims.Role, role),
                new(AppClaims.TokenId, Guid.NewGuid().ToString()),
                new(AppClaims.SecurityStamp, user.SecurityStamp ?? string.Empty),
            }),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        return new IssuedToken(new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
