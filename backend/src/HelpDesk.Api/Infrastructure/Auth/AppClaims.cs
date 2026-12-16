namespace HelpDesk.Api.Infrastructure.Auth;

public static class AppClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string TokenId = "jti";
    public const string Expires = "exp";

    /// <summary>The account's security stamp when the token was issued. A new password changes the stamp, which ends every older token.</summary>
    public const string SecurityStamp = "sstamp";

    /// <summary>Added when the token is checked, never issued: the account still has to choose its own password.</summary>
    public const string PasswordChangeRequired = "pwd_change";

    public const string True = "true";
}
