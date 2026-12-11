using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;

namespace HelpDesk.Api.Services;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    Task<AuthUserDto> GetProfileAsync(int userId, string role, CancellationToken cancellationToken);
}

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    IJwtTokenService tokens,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidCredentials = "Invalid email or password.";

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
        {
            logger.LogInformation("Login refused: unknown or inactive account");
            throw new UnauthorizedException(InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            throw LockedOut(user);
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);

            if (await userManager.IsLockedOutAsync(user))
            {
                logger.LogWarning("User {UserId} was locked out after repeated failed logins", user.Id);
                throw LockedOut(user);
            }

            logger.LogInformation("Login failed for user {UserId}", user.Id);
            throw new UnauthorizedException(InvalidCredentials);
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var roles = await userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? throw new ForbiddenException("Your account has no role. Ask an Admin.");
        var token = tokens.Issue(user, role);

        logger.LogInformation("User {UserId} signed in as {Role}", user.Id, role);
        return new LoginResponse(token.AccessToken, token.ExpiresAtUtc, new AuthUserDto(user.Id, user.Email!, user.FullName, role, user.Department));
    }

    public async Task<AuthUserDto> GetProfileAsync(int userId, string role, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            ?? throw new UnauthorizedException("Your session is no longer valid.");

        return new AuthUserDto(user.Id, user.Email!, user.FullName, role, user.Department);
    }

    private ForbiddenException LockedOut(ApplicationUser user)
    {
        var now = clock.GetUtcNow();
        var remaining = (user.LockoutEnd ?? now) - now;
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));

        return new ForbiddenException($"Your account is locked. Try again in about {minutes} minute(s) or ask an Admin to unlock it.");
    }
}
