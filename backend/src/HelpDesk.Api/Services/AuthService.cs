using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    Task<AuthUserDto> GetProfileAsync(int userId, string role, CancellationToken cancellationToken);

    /// <summary>The signed-in person chooses a new password. Every older token stops working; the answer carries a fresh one.</summary>
    Task<LoginResponse> ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken cancellationToken);

    /// <summary>Ends one token before it expires.</summary>
    Task LogoutAsync(string tokenId, DateTimeOffset tokenExpiresAt, CancellationToken cancellationToken);
}

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    IJwtTokenService tokens,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidCredentials = "Invalid email or password.";

    /// <summary>
    /// A token is still accepted for a moment after its own expiry (the clock skew allowed when it is checked), so a signed-out
    /// token is remembered a little longer than it lives.
    /// </summary>
    private static readonly TimeSpan RevocationGrace = TimeSpan.FromMinutes(1);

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

        var response = await SignInAsync(user);
        logger.LogInformation("User {UserId} signed in as {Role}", user.Id, response.User.Role);
        return response;
    }

    public async Task<AuthUserDto> GetProfileAsync(int userId, string role, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture))
            ?? throw new UnauthorizedException("Your session is no longer valid.");

        return ToDto(user, role);
    }

    public async Task<LoginResponse> ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null || !user.IsActive)
        {
            throw new UnauthorizedException("Your session is no longer valid.");
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            throw LockedOut(user);
        }

        // Typing the current password wrongly counts like a wrong sign-in: someone at an open screen cannot try guesses for ever.
        if (!await userManager.CheckPasswordAsync(user, request.CurrentPassword))
        {
            await userManager.AccessFailedAsync(user);

            if (await userManager.IsLockedOutAsync(user))
            {
                logger.LogWarning("User {UserId} was locked out after repeated wrong current passwords", user.Id);
                throw LockedOut(user);
            }

            logger.LogInformation("Password change refused for user {UserId}: the current password was wrong", user.Id);
            throw Invalid("currentPassword", "The current password is not correct.");
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var wasTemporary = user.MustChangePassword;
        user.MustChangePassword = false;
        user.UpdatedAt = clock.GetUtcNow();

        // This saves the new hash, the new security stamp (which ends every older token) and the cleared flag together.
        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            user.MustChangePassword = wasTemporary;
            throw Invalid("newPassword", string.Join(" ", result.Errors.Select(error => error.Description)));
        }

        // Only the fact is written, never the password.
        db.AuditEntries.Add(new AuditEntry
        {
            ActorId = user.Id,
            Action = AuditActions.PasswordChanged,
            TargetUserId = user.Id,
            Detail = wasTemporary ? "Chose their own password in place of the one an Admin set." : "Changed their own password.",
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} chose a new password", user.Id);
        return await SignInAsync(user);
    }

    public async Task LogoutAsync(string tokenId, DateTimeOffset tokenExpiresAt, CancellationToken cancellationToken)
    {
        if (!await db.RevokedTokens.AnyAsync(token => token.TokenId == tokenId, cancellationToken))
        {
            db.RevokedTokens.Add(new RevokedToken { TokenId = tokenId, ExpiresAt = tokenExpiresAt + RevocationGrace });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.IsDuplicateKey())
            {
                // The same token was signed out a moment before, which is all that was asked for.
                return;
            }
        }

        // Entries of tokens that have expired by themselves are of no use any more. They go in a save of their own, so that two people
        // who sign out at once and clear the same entries cannot undo each other's sign-out.
        var now = clock.GetUtcNow();
        db.RevokedTokens.RemoveRange(await db.RevokedTokens.Where(token => token.ExpiresAt < now).ToListAsync(cancellationToken));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogDebug("Expired sign-outs were already being cleared by another call");
        }
    }

    private async Task<LoginResponse> SignInAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? throw new ForbiddenException("Your account has no role. Ask an Admin.");
        var token = tokens.Issue(user, role);

        return new LoginResponse(token.AccessToken, token.ExpiresAtUtc, ToDto(user, role));
    }

    private static AuthUserDto ToDto(ApplicationUser user, string role) =>
        new(user.Id, user.Email!, user.FullName, role, user.Department, user.MustChangePassword);

    private static ValidationException Invalid(string field, string message) =>
        new([new ValidationFailure(field, message)]);

    private ForbiddenException LockedOut(ApplicationUser user)
    {
        var now = clock.GetUtcNow();
        var remaining = (user.LockoutEnd ?? now) - now;
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));

        return new ForbiddenException($"Your account is locked. Try again in about {minutes} minute(s) or ask an Admin to unlock it.");
    }
}
