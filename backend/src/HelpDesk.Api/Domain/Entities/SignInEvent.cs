using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// One attempt to sign in: who, when, from where and how it ended. It never holds a password. An IP address is personal data, so only
/// Admins see these lines and they are deleted after a while.
/// </summary>
public class SignInEvent
{
    public long Id { get; set; }

    /// <summary>The account the address belongs to. Empty when no account has it.</summary>
    public int? UserId { get; set; }

    public ApplicationUser? User { get; set; }

    /// <summary>The address as it was typed.</summary>
    public string Email { get; set; } = string.Empty;

    public SignInOutcome Outcome { get; set; }

    public string? IpAddress { get; set; }

    /// <summary>The browser and the system in a few words, such as <c>Chrome on Windows</c>.</summary>
    public string Device { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}
