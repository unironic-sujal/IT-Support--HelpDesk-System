using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Auth;

namespace HelpDesk.Api.Services;

public interface ISignInRecorder
{
    /// <summary>Writes down one attempt to sign in. It never throws: a fault here must not keep people out.</summary>
    Task RecordAsync(int? userId, string email, SignInOutcome outcome, SignInClient client);
}

/// <summary>
/// Saves with a database context of its own. When two wrong passwords for one account are counted at the same moment, one of those saves
/// fails and leaves its change behind in the context of the sign-in; saving the line there would fail with it, and a burst of guesses is
/// exactly what the history has to show.
/// </summary>
public sealed class SignInRecorder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SignInRecorder> logger) : ISignInRecorder
{
    public async Task RecordAsync(int? userId, string email, SignInOutcome outcome, SignInClient client)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SignInEvents.Add(new SignInEvent
            {
                UserId = userId,
                Email = email,
                Outcome = outcome,
                IpAddress = client.IpAddress,
                Device = client.Device,
                CreatedAt = clock.GetUtcNow(),
            });

            // No cancellation token: hanging up early must not keep an attempt out of the history.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "A sign-in ({Outcome}) of user {UserId} could not be written to the sign-in history", outcome, userId);
        }
    }
}
