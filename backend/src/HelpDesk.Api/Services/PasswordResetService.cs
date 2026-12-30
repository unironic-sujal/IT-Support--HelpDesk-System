using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services;

public interface IPasswordResetService
{
    /// <summary>Sends a link to the address when it belongs to an active account. It says nothing about whether it did.</summary>
    Task RequestAsync(string email, CancellationToken cancellationToken);

    /// <summary>Chooses a new password with the token of an emailed link. A link works once.</summary>
    Task CompleteAsync(string token, string newPassword, CancellationToken cancellationToken);
}

/// <summary>
/// "I forgot my password". The person gets a link by email that works once for 30 minutes. Nothing the API says reveals whether an
/// address has an account, and only a hash of the token is kept. Choosing a password this way ends every open session, clears a
/// lockout (the person has just shown that they can read the mailbox) and leaves one audit line.
/// </summary>
public sealed class PasswordResetService(
    UserManager<ApplicationUser> users,
    AppDbContext db,
    IEmailOutbox outbox,
    IOptions<NotificationOptions> notifications,
    TimeProvider clock,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    /// <summary>How long a link works.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);

    /// <summary>Asking again within this time sends nothing new, so an address cannot be flooded with emails.</summary>
    public static readonly TimeSpan ResendAfter = TimeSpan.FromMinutes(2);

    /// <summary>Rows this long past their expiry are of no use any more and are removed.</summary>
    private static readonly TimeSpan KeepExpired = TimeSpan.FromDays(1);

    private const string UnusableLink = "This link has expired or has already been used. Ask for a new one.";

    public async Task RequestAsync(string email, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || !user.IsActive || string.IsNullOrEmpty(user.Email))
        {
            logger.LogInformation("A password reset was asked for an unknown or inactive account");
            return;
        }

        var now = clock.GetUtcNow();
        var askedAfter = now - ResendAfter;
        if (await db.PasswordResetTokens.AnyAsync(
                token => token.UserId == user.Id && token.UsedAt == null && token.ExpiresAt > now && token.CreatedAt > askedAfter,
                cancellationToken))
        {
            logger.LogInformation("A password reset was asked again for user {UserId} within {Minutes} minutes: no new link", user.Id, ResendAfter.TotalMinutes);
            return;
        }

        // A new link replaces the ones sent before it.
        var forgetBefore = now - KeepExpired;
        db.PasswordResetTokens.RemoveRange(await db.PasswordResetTokens
            .Where(token => (token.UserId == user.Id && token.UsedAt == null) || token.ExpiresAt < forgetBefore)
            .ToListAsync(cancellationToken));

        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Hash(secret),
            CreatedAt = now,
            ExpiresAt = now + LinkLifetime,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another call replaced the same old link a moment before and sends the email. An error here would tell a stranger that the
            // address has an account.
            logger.LogInformation("A password reset was asked for user {UserId} twice at once: no second link", user.Id);
            return;
        }

        // The token is in the part after #, which the browser never sends to a server: it stays out of access logs and Referer headers.
        var link = $"{notifications.Value.PublicBaseUrl.TrimEnd('/')}/reset-password#token={secret}";
        outbox.Enqueue(new OutboundEmail(EmailTemplate.Render(user.Email, Content(link)), "PasswordReset", "-", user.Id));

        logger.LogInformation("A password reset link was sent to user {UserId}", user.Id);
    }

    public async Task CompleteAsync(string token, string newPassword, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hash = Hash(token.Trim());

        var link = await db.PasswordResetTokens
            .Include(item => item.User)
            .FirstOrDefaultAsync(item => item.TokenHash == hash && item.UsedAt == null && item.ExpiresAt > now, cancellationToken);
        var user = link?.User;
        if (link is null || user is null || !user.IsActive)
        {
            // One message for a link that never existed, one that ran out and one that was used: none of them says which.
            logger.LogInformation("A password reset link was refused: it is unknown, used or expired");
            throw Invalid("token", UnusableLink);
        }

        // The password is checked before the link is used, so a password the rules refuse can be replaced by a better one.
        foreach (var validator in users.PasswordValidators)
        {
            var result = await validator.ValidateAsync(users, user, newPassword);
            if (!result.Succeeded)
            {
                throw Invalid("newPassword", string.Join(" ", result.Errors.Select(error => error.Description)));
            }
        }

        // Using the link comes first: when two people use it at the same moment, only the save that still finds it unused succeeds.
        link.UsedAt = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogInformation("A password reset link was refused: it was used a moment before");
            throw Invalid("token", UnusableLink);
        }

        user.PasswordHash = users.PasswordHasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        user.UpdatedAt = now;
        Succeeded(await users.UpdateAsync(user), "newPassword");

        // A new stamp ends every session that is open, wherever it is.
        Succeeded(await users.UpdateSecurityStampAsync(user), "newPassword");
        Succeeded(await users.SetLockoutEndDateAsync(user, null), "newPassword");
        Succeeded(await users.ResetAccessFailedCountAsync(user), "newPassword");

        // Only the fact is written, never the password or the token.
        db.AuditEntries.Add(new AuditEntry
        {
            ActorId = user.Id,
            Action = AuditActions.PasswordReset,
            TargetUserId = user.Id,
            Detail = "Chose a new password with the link in a reset email. Open sessions were ended and a lockout cleared.",
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} chose a new password with a reset link", user.Id);
    }

    private static EmailContent Content(string link) => new(
        Subject: "Reset your HelpDesk password",
        Heading: "Reset your password",
        Intro: $"Someone asked to reset the password of your HelpDesk account. Choose a new one with the button below. "
            + $"The link works once and for {LinkLifetime.TotalMinutes:0} minutes. If this was not you, ignore this email: your password stays as it is.",
        Facts: [],
        ButtonLabel: "Choose a new password",
        Link: link,
        Footer: "Never pass this link on. The help desk will not ask you for it.");

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static void Succeeded(IdentityResult result, string field)
    {
        if (!result.Succeeded)
        {
            throw new ValidationException(result.Errors.Select(error => new ValidationFailure(field, error.Description)));
        }
    }

    private static ValidationException Invalid(string field, string message) => new([new ValidationFailure(field, message)]);
}
