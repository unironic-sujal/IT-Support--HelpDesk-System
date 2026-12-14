using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>
/// Keeps count of how often AI help was shown and how often it was used. A record holds the kind, the person, the provider,
/// whether the fallback answered and the outcome: never the text that was typed or the answer that came back.
/// </summary>
public interface IAiInteractionLog
{
    /// <summary>Records that help was shown and returns the id the screen sends back when the person goes on with it.</summary>
    Task<long> ShownAsync(AiInteractionKind kind, int userId, string provider, bool isFallback, int? requestId, CancellationToken cancellationToken);

    /// <summary>True when this help was shown to this person (for this kind) and has not been used yet.</summary>
    Task<bool> IsOpenAsync(long interactionId, int userId, AiInteractionKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the help as used and links it to the request it led to. It only works for the person who was shown the help, for
    /// the same kind, and once: anything else changes nothing and returns false. Counting must never break the real action, so
    /// the caller ignores a false.
    /// </summary>
    Task<bool> MarkUsedAsync(long interactionId, int userId, AiInteractionKind kind, int requestId, CancellationToken cancellationToken);
}

public sealed class AiInteractionLog(AppDbContext db, TimeProvider clock) : IAiInteractionLog
{
    public async Task<long> ShownAsync(AiInteractionKind kind, int userId, string provider, bool isFallback, int? requestId, CancellationToken cancellationToken)
    {
        var interaction = new AiInteraction
        {
            Kind = kind,
            UserId = userId,
            RequestId = requestId,
            Provider = provider.Length > 30 ? provider[..30] : provider,
            IsFallback = isFallback,
            Outcome = AiInteractionOutcome.Shown,
            CreatedAt = clock.GetUtcNow(),
        };

        db.AiInteractions.Add(interaction);
        await db.SaveChangesAsync(cancellationToken);
        return interaction.Id;
    }

    public Task<bool> IsOpenAsync(long interactionId, int userId, AiInteractionKind kind, CancellationToken cancellationToken) =>
        db.AiInteractions.AnyAsync(
            item => item.Id == interactionId && item.UserId == userId && item.Kind == kind && item.Outcome == AiInteractionOutcome.Shown,
            cancellationToken);

    public async Task<bool> MarkUsedAsync(long interactionId, int userId, AiInteractionKind kind, int requestId, CancellationToken cancellationToken)
    {
        var interaction = await db.AiInteractions.FirstOrDefaultAsync(
            item => item.Id == interactionId && item.UserId == userId && item.Kind == kind && item.Outcome == AiInteractionOutcome.Shown,
            cancellationToken);

        if (interaction is null)
        {
            return false;
        }

        interaction.Outcome = AiInteractionOutcome.Used;
        interaction.RequestId = requestId;
        interaction.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
