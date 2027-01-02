using System.Globalization;
using System.Security.Cryptography;
using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services;

public interface IAuthService
{
    /// <summary>Signs someone in, or refuses. Either way one line is left in the sign-in history.</summary>
    Task<LoginResponse> LoginAsync(LoginRequest request, SignInClient client, CancellationToken cancellationToken);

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
    IEmailOutbox outbox,
    IOptions<NotificationOptions> notifications,
    ISignInRecorder signIns,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    /// <summary>
    /// The one answer to every sign-in that fails: a wrong password, an unknown or inactive account and a locked one. It does not say
    /// which, so it cannot be used to find out who has an account. The owner of a locked account is told by email instead.
    /// </summary>
    public const string SignInRefused =
        "We couldn't sign you in. Check your email and password. If you've tried several times, reset your password or contact IT support.";

    /// <summary>
    /// No refused sign-in is answered sooner than this. Counting a wrong password takes a few milliseconds more than refusing an unknown
    /// address, and without a common minimum that difference could be measured.
    /// </summary>
    public static readonly TimeSpan MinimumRefusalTime = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The hash of a password nobody knows. It is checked when there is no password to check, so that an unknown or locked account
    /// takes about as long to answer as a wrong password does.
    /// </summary>
    private static readonly string DecoyHash = new PasswordHasher<ApplicationUser>()
        .HashPassword(new ApplicationUser(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    /// <summary>
    /// A token is still accepted for a moment after its own expiry (the clock skew allowed when it is checked), so a signed-out
    /// token is remembered a little longer than it lives.
    /// </summary>
    private static readonly TimeSpan RevocationGrace = TimeSpan.FromMinutes(1);

    public async Task<LoginResponse> LoginAsync(LoginRequest request, SignInClient client, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        try
        {
            return await CheckAndSignInAsync(request, client);
        }
        catch (UnauthorizedException)
        {
            var left = MinimumRefusalTime - clock.GetElapsedTime(started);
            if (left > TimeSpan.Zero)
            {
                await Task.Delay(left, clock, cancellationToken);
            }

            throw;
        }
    }

    private async Task<LoginResponse> CheckAndSignInAsync(LoginRequest request, SignInClient client)
    {
        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
        {
            CheckDecoy(request.Password);
            logger.LogInformation("Login refused: unknown or inactive account");
            await signIns.RecordAsync(user?.Id, email, user is null ? SignInOutcome.UnknownAccount : SignInOutcome.InactiveAccount, client);
            throw new UnauthorizedException(SignInRefused);
        }

        // The right password gets the same answer while the account is locked: a different one would confirm a guess.
        if (await userManager.IsLockedOutAsync(user))
        {
            CheckDecoy(request.Password);
            logger.LogInformation("Login refused for user {UserId}: the account is locked", user.Id);
            await signIns.RecordAsync(user.Id, email, SignInOutcome.RefusedWhileLocked, client);
            throw new UnauthorizedException(SignInRefused);
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            var locked = await CountWrongPasswordAsync(user);
            if (!locked)
            {
                logger.LogInformation("Login failed for user {UserId}", user.Id);
            }

            await signIns.RecordAsync(user.Id, email, locked ? SignInOutcome.AccountLocked : SignInOutcome.WrongPassword, client);

            throw new UnauthorizedException(SignInRefused);
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var response = await SignInAsync(user);
        logger.LogInformation("User {UserId} signed in as {Role}", user.Id, response.User.Role);
        await signIns.RecordAsync(user.Id, email, SignInOutcome.SignedIn, client);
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
            if (await CountWrongPasswordAsync(user))
            {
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

    /// <summary>
    /// Counts a wrong password. When it is the one that locks the account, the owner gets one email about it: later attempts are refused
    /// before they are counted. Returns whether the account is locked now.
    /// </summary>
    private async Task<bool> CountWrongPasswordAsync(ApplicationUser user)
    {
        var counted = await userManager.AccessFailedAsync(user);
        if (!await userManager.IsLockedOutAsync(user))
        {
            return false;
        }

        // A save that lost to another attempt at the same moment did not lock anything itself, so it sends nothing.
        if (counted.Succeeded && !string.IsNullOrEmpty(user.Email))
        {
            logger.LogWarning("User {UserId} was locked out after repeated wrong passwords", user.Id);
            outbox.Enqueue(new OutboundEmail(EmailTemplate.Render(user.Email, LockedContent()), "AccountLocked", "-", user.Id));
        }

        return true;
    }

    private EmailContent LockedContent()
    {
        var lockout = userManager.Options.Lockout;
        var minutes = lockout.DefaultLockoutTimeSpan.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);

        return new EmailContent(
            Subject: "Your HelpDesk account is locked",
            Heading: "Your account is locked",
            Intro: $"The wrong password was entered {lockout.MaxFailedAccessAttempts} times in a row, so we locked your HelpDesk account for {minutes} minutes. "
                + "If this was you, wait until it unlocks by itself, or reset your password to unlock it now. "
                + "If this was not you, someone may be trying to get in: tell IT support. Your password has not been changed.",
            Facts:
            [
                ("Locked at", clock.GetUtcNow().ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture)),
                ("Unlocks by itself", $"After {minutes} minutes"),
            ],
            ButtonLabel: "Reset your password",
            Link: $"{notifications.Value.PublicBaseUrl.TrimEnd('/')}/forgot-password",
            Footer: "The help desk will never ask you for your password.");
    }

    private void CheckDecoy(string password) =>
        userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DecoyHash, password);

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

    /// <summary>For someone who is signed in already. They know that the account exists, so they are told plainly that it is locked.</summary>
    private ForbiddenException LockedOut(ApplicationUser user)
    {
        var now = clock.GetUtcNow();
        var remaining = (user.LockoutEnd ?? now) - now;
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));

        return new ForbiddenException($"Your account is locked. Try again in about {minutes} minute(s) or ask an Admin to unlock it.");
    }
}
