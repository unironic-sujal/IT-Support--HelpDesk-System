namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// A sign-in token that was ended on purpose (signing out). A token is a signed text the server cannot take back, so the id of
/// each ended one is kept here until it would have expired anyway; after that the row has no use and is removed.
/// </summary>
public class RevokedToken
{
    /// <summary>The <c>jti</c> of the token.</summary>
    public string TokenId { get; set; } = string.Empty;

    /// <summary>When the token stops working by itself. Rows past this moment are removed.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}
