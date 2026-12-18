namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// A link a person asked for because they forgot their password. The link carries a random token; only a hash of it is kept
/// here, so a copy of the database cannot be used to reset anyone's password. A link works once and only until it expires.
/// </summary>
public class PasswordResetToken
{
    public long Id { get; set; }

    public int UserId { get; set; }

    public ApplicationUser? User { get; set; }

    /// <summary>SHA-256 of the token in the emailed link, as 64 hexadecimal characters. The token itself is never stored.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When the link was used to choose a password. Null while it can still be used.</summary>
    public DateTimeOffset? UsedAt { get; set; }
}
