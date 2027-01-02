using System.Security.Claims;
using System.Text;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HelpDesk.Api.Infrastructure.Auth;

public static class AuthServiceCollectionExtensions
{
    public static IServiceCollection AddHelpDeskIdentity(this IServiceCollection services)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireDigit = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<AppDbContext>();

        return services;
    }

    /// <summary>
    /// A token is only as good as the account behind it, so the account is read again on every request. Deactivating a user, changing
    /// their role, a new password (it changes the security stamp) and signing out all take effect at once, and the account's
    /// "must choose a password" flag is added to the request for <see cref="PasswordChangeRequiredMiddleware"/>.
    /// </summary>
    private static async Task ValidateAccountAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        var subject = principal?.FindFirst(AppClaims.Subject)?.Value;
        var role = principal?.FindFirst(AppClaims.Role)?.Value;
        var tokenId = principal?.FindFirst(AppClaims.TokenId)?.Value;
        var stamp = principal?.FindFirst(AppClaims.SecurityStamp)?.Value;
        if (!int.TryParse(subject, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var userId)
            || role is null
            || string.IsNullOrEmpty(tokenId)
            || string.IsNullOrEmpty(stamp))
        {
            context.Fail("The token has no valid user.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var account = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId
                && user.IsActive
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id && db.Roles.Any(item => item.Id == userRole.RoleId && item.Name == role)))
            .Select(user => new
            {
                user.SecurityStamp,
                user.MustChangePassword,
                SignedOut = db.RevokedTokens.Any(token => token.TokenId == tokenId),
            })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (account is null)
        {
            context.Fail("The account is no longer active.");
        }
        else if (account.SignedOut)
        {
            context.Fail("The token was signed out.");
        }
        else if (!string.Equals(account.SecurityStamp, stamp, StringComparison.Ordinal))
        {
            context.Fail("The password changed after this token was issued.");
        }
        else if (account.MustChangePassword && principal?.Identity is ClaimsIdentity identity)
        {
            identity.AddClaim(new Claim(AppClaims.PasswordChangeRequired, AppClaims.True));
        }
    }

    public static IServiceCollection AddHelpDeskAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddSingleton<ISignInRecorder, SignInRecorder>();
        services.AddScoped<ISignInHistoryService, SignInHistoryService>();
        services.AddHostedService<SignInHistoryCleanup>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AppClaims.Name,
                    RoleClaimType = AppClaims.Role,
                };

                bearer.Events = new JwtBearerEvents { OnTokenValidated = ValidateAccountAsync };
            });

        // Deny by default: every endpoint needs a signed-in user unless it is marked [AllowAnonymous].
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }
}
